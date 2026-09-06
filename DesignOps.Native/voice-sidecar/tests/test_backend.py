"""Offline tests: no HTTP socket, provider call, microphone or playback is opened."""
import importlib.util
import os
from pathlib import Path
import sys
import threading
import time
import unittest
from types import SimpleNamespace
from unittest.mock import Mock, patch

os.environ["DESIGNOPS_SIDECAR_NO_DOTENV"] = "1"
os.environ["YANDEX_API_KEY"] = ""
os.environ["YANDEX_IAM_TOKEN"] = ""
os.environ["YANDEX_FOLDER_ID"] = ""
os.environ["VOICE_BACKEND_PORT"] = "8765"
spec = importlib.util.spec_from_file_location("designops_sidecar_test", Path(__file__).resolve().parents[1] / "backend.py")
backend = importlib.util.module_from_spec(spec)
sys.modules[spec.name] = backend
spec.loader.exec_module(backend)


class ContractTests(unittest.TestCase):
    def test_health_has_native_identity_without_opening_audio(self):
        audio = Mock()
        with patch.object(backend, "pyaudio", audio), patch.object(backend, "get_speechkit_channel") as channel:
            code, payload = backend.dispatch("GET", "/health")
        self.assertEqual(200, code)
        self.assertEqual("designops-voice", payload["service"])
        self.assertEqual("speechkit", payload["dictationMode"])
        audio.PyAudio.assert_not_called()
        channel.assert_not_called()

    def test_get_cannot_start_recording(self):
        with patch.object(backend.dictation, "start") as start:
            self.assertEqual(404, backend.dispatch("GET", "/dictation/start")[0])
        start.assert_not_called()

    def test_removed_integrations_are_not_exposed(self):
        for path in ("/assistant", "/meeting/start", "/meeting/stop", "/translate", "/typograph", "/audio/devices"):
            self.assertEqual(404, backend.dispatch("POST", path)[0])
            self.assertEqual(404, backend.dispatch("GET", path)[0])

    def test_native_routes_keep_response_contract(self):
        for route, owner, name in (("/dictation/start", backend.dictation, "start"),
                                   ("/dictation/stop", backend.dictation, "stop"),
                                   ("/assistant/start", backend.assistant, "start"),
                                   ("/assistant/stop", backend.assistant, "stop"),
                                   ("/assistant/toggle", backend.assistant, "toggle")):
            with patch.object(owner, name, return_value={"ok": True, "active": False}) as action:
                self.assertEqual((200, {"ok": True, "active": False}), backend.dispatch("POST", route))
                action.assert_called_once()

    def test_unfinished_stop_is_not_acknowledged(self):
        with patch.object(backend.dictation, "stop", return_value={"active": True, "status": "stopping"}):
            status, result = backend.dispatch("POST", "/dictation/stop")
        self.assertEqual(503, status)
        self.assertNotIn("ok", result)

    def test_errors_never_expose_provider_payload(self):
        with patch.object(backend.dictation, "start", side_effect=RuntimeError("synthetic-secret transcript")):
            status, result = backend.dispatch("POST", "/dictation/start")
        self.assertEqual(200, status)
        self.assertFalse(result["ok"])
        self.assertNotIn("synthetic-secret", str(result))

    def test_native_request_is_allowed(self):
        self.assertTrue(backend.request_allowed({"Host": "127.0.0.1:8765", "Content-Type": "application/json; charset=utf-8"}, "POST"))

    def test_browser_and_rebinding_requests_are_rejected(self):
        cases = ({"Origin": "https://example.org"}, {"Origin": "null"}, {"Sec-Fetch-Site": "same-origin"},
                 {"Host": "example.org:8765"}, {"Content-Type": "text/plain"})
        for extra in cases:
            headers = {"Host": "127.0.0.1:8765", "Content-Type": "application/json", **extra}
            self.assertFalse(backend.request_allowed(headers, "POST"))

    def test_missing_dependencies_fail_before_thread_start(self):
        with patch.object(backend, "pyaudio", None):
            self.assertFalse(backend.DictationService().start()["ok"])
            self.assertFalse(backend.NativeVoiceAssistant().start()["ok"])

    def test_credentials_required_before_audio(self):
        with self.assertRaises(RuntimeError):
            backend.speechkit_auth_metadata()


class DictationTests(unittest.TestCase):
    def setUp(self):
        self.started = threading.Event()

    def fake_recognizer(self, client):
        self.started.set()
        client.session.stop_event.wait(1)
        client.session.final_text = "Синтетический результат"

    def test_stop_releases_session_and_forgets_returned_text(self):
        service = backend.DictationService()
        with patch.object(backend, "pyaudio", object()), patch.object(backend, "speechkit_imports_ready", return_value=True), \
             patch.object(backend, "speechkit_auth_metadata", return_value=()), \
             patch.object(backend.SpeechKitStreamingClient, "run", lambda client: self.fake_recognizer(client)):
            self.assertTrue(service.start()["ok"])
            self.assertTrue(self.started.wait(1))
            result = service.stop()
        self.assertTrue(result["ok"])
        self.assertFalse(result["active"])
        self.assertEqual("Синтетический результат", result["text"])
        self.assertEqual("", service.partial()["partial"])
        self.assertFalse(service.stop()["ok"])
        self.assertTrue(backend.AUDIO_GATE.acquire(blocking=False))
        backend.AUDIO_GATE.release()

    def test_competing_voice_session_is_rejected(self):
        backend.AUDIO_GATE.acquire()
        try:
            with patch.object(backend, "pyaudio", object()), patch.object(backend, "speechkit_imports_ready", return_value=True), \
                 patch.object(backend, "speechkit_auth_metadata", return_value=()):
                result = backend.DictationService().start()
                self.assertFalse(result["ok"])
                self.assertFalse(result["active"])
        finally:
            backend.AUDIO_GATE.release()

    def test_recognition_error_keeps_partial_text_without_reporting_success(self):
        service = backend.DictationService()

        def failing_recognizer(client):
            client.session.partial = "Синтетический частичный текст"
            raise RuntimeError("synthetic-secret-provider-detail")

        with patch.object(backend, "pyaudio", object()), patch.object(backend, "speechkit_imports_ready", return_value=True), \
             patch.object(backend, "speechkit_auth_metadata", return_value=()), \
             patch.object(backend.SpeechKitStreamingClient, "run", failing_recognizer):
            self.assertTrue(service.start()["ok"])
            service.session.thread.join(timeout=1)
            self.assertFalse(service.session.thread.is_alive())
            self.assertFalse(service.partial()["ok"])
            result = service.stop()
        self.assertFalse(result["ok"])
        self.assertFalse(result["active"])
        self.assertEqual("Синтетический частичный текст", result["text"])
        self.assertTrue(result["error"])
        self.assertNotIn("synthetic-secret", str(result))
        self.assertEqual("", service.partial()["partial"])
        self.assertTrue(backend.AUDIO_GATE.acquire(blocking=False))
        backend.AUDIO_GATE.release()

    def test_partial_and_final_refinement_reuse_legacy_parser(self):
        session = backend.DictationSession()
        client = backend.SpeechKitStreamingClient(session)
        def event(name, text):
            alternatives = [SimpleNamespace(text=text)]
            field = SimpleNamespace(alternatives=alternatives)
            if name == "final_refinement":
                field = SimpleNamespace(normalized_text=field)
            return SimpleNamespace(WhichOneof=lambda _: name, **{name: field})
        client._handle_response(event("partial", "Привет"))
        self.assertEqual("Привет", session.partial)
        client._handle_response(event("final", "привет дизайнер"))
        client._handle_response(event("final_refinement", "Привет, дизайнер!"))
        self.assertEqual("Привет, дизайнер!", session.final_text)

    def test_stub_status_cannot_become_recognition(self):
        self.assertEqual("", backend.best_recognition_text("", "Stub dictation... 3s"))
        self.assertEqual("Текст", backend.best_recognition_text("Текст", "Recording..."))


if __name__ == "__main__":
    unittest.main()
