#!/usr/bin/env python3
"""Optional DesignOps Native voice sidecar, curated from the legacy backend.

Loopback HTTP only. No browser proxy, files/recordings, transcription archive,
translation, automatic LLM cleanup, warmup or development recognition stubs.
Import and /health never open audio devices or contact a cloud service.
"""
from __future__ import annotations

import asyncio
import base64
import json
import os
import sys
import threading
import time
from dataclasses import dataclass, field
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Any
from urllib.parse import quote

try:
    from dotenv import load_dotenv
except ImportError:
    load_dotenv = None
try:
    import pyaudiowpatch as pyaudio
except (ImportError, OSError):
    pyaudio = None
try:
    import websockets
except (ImportError, OSError):
    websockets = None
try:
    import grpc
    import yandex.cloud.ai.stt.v3.stt_pb2 as stt_pb2
    import yandex.cloud.ai.stt.v3.stt_service_pb2_grpc as stt_service_pb2_grpc
except (ImportError, OSError):
    grpc = stt_pb2 = stt_service_pb2_grpc = None

BASE_DIR = Path(__file__).resolve().parent
if load_dotenv and os.getenv("DESIGNOPS_SIDECAR_NO_DOTENV") != "1":
    load_dotenv(BASE_DIR / ".env", override=False)

# Hosts/endpoints are deliberately fixed: settings cannot expose the microphone
# control server to a LAN or send credentials/audio to a substituted endpoint.
HOST = "127.0.0.1"
PORT = int(os.getenv("VOICE_BACKEND_PORT", "8765"))
YANDEX_STT_ENDPOINT = "stt.api.cloud.yandex.net:443"
YANDEX_REALTIME_ENDPOINT = "wss://ai.api.cloud.yandex.net/v1/realtime"
YANDEX_API_KEY = os.getenv("YANDEX_API_KEY", "")
YANDEX_IAM_TOKEN = os.getenv("YANDEX_IAM_TOKEN", "")
YANDEX_FOLDER_ID = os.getenv("YANDEX_FOLDER_ID", "")
YANDEX_STT_LANGUAGE = os.getenv("YANDEX_STT_LANGUAGE", "ru-RU")
YANDEX_REALTIME_MODEL = os.getenv("YANDEX_REALTIME_MODEL", "speech-realtime-250923")
YANDEX_REALTIME_VOICE = os.getenv("YANDEX_REALTIME_VOICE", "marina")
VOICE_MIC_DEVICE_INDEX = os.getenv("VOICE_MIC_DEVICE_INDEX", "")
VOICE_CHUNK_FRAMES = 1600
MAX_SESSION_SECONDS = 295
MAX_TEXT_CHARS = 64000
AUDIO_GATE = threading.Lock()
speechkit_channel: Any = None
speechkit_channel_lock = threading.Lock()


def dictation_mode() -> str:
    return "speechkit"  # Native must never mistake generated stub text for speech.


def speechkit_auth_metadata() -> tuple[tuple[str, str], ...]:
    if YANDEX_API_KEY:
        return (("authorization", f"Api-Key {YANDEX_API_KEY}"),)
    if YANDEX_IAM_TOKEN:
        return (("authorization", f"Bearer {YANDEX_IAM_TOKEN}"),)
    raise RuntimeError("Configure a Yandex API key or IAM token in the local .env.")


def yandex_realtime_auth_header() -> str:
    return speechkit_auth_metadata()[0][1]


def yandex_realtime_model_uri() -> str:
    if YANDEX_REALTIME_MODEL.startswith("gpt://"):
        return YANDEX_REALTIME_MODEL
    if not YANDEX_FOLDER_ID:
        raise RuntimeError("Configure YANDEX_FOLDER_ID for the realtime assistant.")
    return f"gpt://{YANDEX_FOLDER_ID}/{YANDEX_REALTIME_MODEL}"


def speechkit_imports_ready() -> bool:
    return grpc is not None and stt_pb2 is not None and stt_service_pb2_grpc is not None


def get_speechkit_channel() -> Any:
    global speechkit_channel
    if not speechkit_imports_ready():
        raise RuntimeError("Install the SpeechKit gRPC dependencies and generated v3 modules.")
    with speechkit_channel_lock:
        if speechkit_channel is None:
            speechkit_channel = grpc.secure_channel(YANDEX_STT_ENDPOINT, grpc.ssl_channel_credentials())
        return speechkit_channel


async def yandex_realtime_connect(url: str, headers: dict[str, str]) -> Any:
    try:
        return await websockets.connect(url, additional_headers=headers, open_timeout=2, close_timeout=1,
                                        max_size=2_000_000, max_queue=8)
    except TypeError:
        return await websockets.connect(url, extra_headers=headers, open_timeout=2, close_timeout=1,
                                        max_size=2_000_000, max_queue=8)


def safe_error(area: str) -> str:
    # Provider exceptions may contain credentials, transcripts or local device paths.
    return f"{area} failed. Check dependencies, device access and Yandex configuration."


def completed_event() -> threading.Event:
    event = threading.Event()
    event.set()
    return event


def close_audio_resources(audio: Any, *streams: Any) -> bool:
    for stream in streams:
        if stream is not None:
            try:
                stream.stop_stream()
            except Exception:
                pass
            try:
                stream.close()
            except Exception:
                pass
    if audio is not None:
        try:
            audio.terminate()
        except Exception:
            return False  # The worker remains active; Native must not claim that audio stopped.
    return True


@dataclass
class DictationSession:
    active: bool = False
    started_at: float = 0.0
    partial: str = ""
    final_text: str = ""
    error: str = ""
    stop_event: threading.Event = field(default_factory=threading.Event)
    thread: threading.Thread | None = None
    call: Any = None
    audio_closed: threading.Event = field(default_factory=completed_event)


class DictationService:
    def __init__(self) -> None:
        self.session = DictationSession()
        self.lock = threading.RLock()

    def start(self) -> dict[str, Any]:
        with self.lock:
            if self.session.thread and self.session.thread.is_alive():
                return {"ok": True, "active": True, "status": "already_recording", "mode": "speechkit"}
            if pyaudio is None or not speechkit_imports_ready():
                return {"ok": False, "active": False, "error": "Install the optional voice dependencies."}
            speechkit_auth_metadata()  # Validate before any microphone is opened.
            if not AUDIO_GATE.acquire(blocking=False):
                return {"ok": False, "active": False, "error": "Another voice session is using audio."}
            session = DictationSession(active=True, started_at=time.monotonic())
            self.session = session
            session.thread = threading.Thread(target=self._record, args=(session,), daemon=True)
            try:
                session.thread.start()
            except Exception:
                session.active = False
                AUDIO_GATE.release()
                raise
            return {"ok": True, "active": True, "status": "recording", "mode": "speechkit"}

    def _record(self, session: DictationSession) -> None:
        try:
            SpeechKitStreamingClient(session).run()
        except Exception:
            if not session.stop_event.is_set():
                session.error = safe_error("SpeechKit")
        finally:
            # A device still unwinding keeps this worker alive; stop must not falsely acknowledge it.
            session.audio_closed.wait()
            session.active = False
            AUDIO_GATE.release()

    def partial(self) -> dict[str, Any]:
        with self.lock:
            return {"ok": not bool(self.session.error), "active": self.session.active,
                    "partial": self.session.partial[:MAX_TEXT_CHARS], "error": self.session.error}

    def stop(self) -> dict[str, Any]:
        with self.lock:
            session = self.session
            session.stop_event.set()
            if session.call is not None:
                session.call.cancel()
            thread = session.thread
        if thread:
            thread.join(timeout=2)
            if thread.is_alive():
                # Missing `ok` prevents Native from falsely acknowledging that audio stopped.
                return {"active": True, "status": "stopping", "error": "Audio has not stopped yet."}
        with self.lock:
            text = best_recognition_text(session.final_text, session.partial)[:MAX_TEXT_CHARS]
            error = session.error
            if self.session is session:
                self.session = DictationSession()  # Forget transcript after it has been returned.
        return {"ok": bool(text) and not bool(error), "active": False, "text": text, "mode": "speechkit",
                "error": error or ("" if text else "No recognized speech was received.")}


# SpeechKit request/response and realtime audio classes adapted from legacy backend.py.
def first_alternative_text(alternatives: Any) -> str:
    if not alternatives:
        return ""
    return str(alternatives[0].text).strip()


def usable_recognition_text(text: str) -> str:
    candidate = text.strip()
    if not candidate:
        return ""
    status_prefixes = (
        "Connecting to SpeechKit",
        "Stub dictation",
        "Recording...",
    )
    if any(candidate.startswith(prefix) for prefix in status_prefixes):
        return ""
    return candidate


def best_recognition_text(final_text: str, partial_text: str) -> str:
    final_candidate = usable_recognition_text(final_text)
    partial_candidate = usable_recognition_text(partial_text)
    if not final_candidate:
        return partial_candidate
    if not partial_candidate:
        return final_candidate
    if len(partial_candidate) > len(final_candidate):
        return partial_candidate
    return final_candidate


class SpeechKitStreamingClient:
    def __init__(self, session: DictationSession) -> None:
        self.session = session
        self.sample_rate = 16000
        self.chunk_frames = VOICE_CHUNK_FRAMES
        self.final_segments: list[str] = []

    def run(self) -> None:
        channel = get_speechkit_channel()
        stub = stt_service_pb2_grpc.RecognizerStub(channel)
        requests = self._request_stream()
        call = stub.RecognizeStreaming(requests, metadata=speechkit_auth_metadata(), timeout=MAX_SESSION_SECONDS + 3)
        self.session.call = call
        if self.session.stop_event.is_set():
            call.cancel()
        try:
            for response in call:
                self._handle_response(response)
                if self.session.stop_event.is_set():
                    break
        finally:
            call.cancel()
            try:
                requests.close()
            except ValueError:
                pass  # gRPC may still be unwinding its generator thread.

    def _request_stream(self) -> Any:
        yield stt_pb2.StreamingRequest(session_options=self._streaming_options())

        if self.session.stop_event.is_set():
            return
        self.session.audio_closed.clear()
        audio = None
        stream = None
        try:
            audio = pyaudio.PyAudio()
            kwargs: dict[str, Any] = {
                "format": pyaudio.paInt16,
                "channels": 1,
                "rate": self.sample_rate,
                "input": True,
                "frames_per_buffer": self.chunk_frames,
            }
            if VOICE_MIC_DEVICE_INDEX.strip():
                kwargs["input_device_index"] = int(VOICE_MIC_DEVICE_INDEX)
            stream = audio.open(**kwargs)
            while not self.session.stop_event.is_set() and time.monotonic() - self.session.started_at < MAX_SESSION_SECONDS:
                data = stream.read(self.chunk_frames, exception_on_overflow=False)
                if data:
                    yield stt_pb2.StreamingRequest(chunk=stt_pb2.AudioChunk(data=data))
        finally:
            if close_audio_resources(audio, stream):
                self.session.audio_closed.set()
            else:
                self.session.error = safe_error("Audio shutdown")

    def _streaming_options(self) -> Any:
        return stt_pb2.StreamingOptions(
            recognition_model=stt_pb2.RecognitionModelOptions(
                audio_format=stt_pb2.AudioFormatOptions(
                    raw_audio=stt_pb2.RawAudio(
                        audio_encoding=stt_pb2.RawAudio.LINEAR16_PCM,
                        sample_rate_hertz=self.sample_rate,
                        audio_channel_count=1,
                    )
                ),
                text_normalization=stt_pb2.TextNormalizationOptions(
                    text_normalization=stt_pb2.TextNormalizationOptions.TEXT_NORMALIZATION_ENABLED,
                    profanity_filter=True,
                    literature_text=False,
                ),
                language_restriction=stt_pb2.LanguageRestrictionOptions(
                    restriction_type=stt_pb2.LanguageRestrictionOptions.WHITELIST,
                    language_code=[YANDEX_STT_LANGUAGE],
                ),
                audio_processing_type=stt_pb2.RecognitionModelOptions.REAL_TIME,
            )
        )

    def _handle_response(self, response: Any) -> None:
        event_type = response.WhichOneof("Event")
        if event_type == "partial":
            text = first_alternative_text(response.partial.alternatives)
            self._set_partial(text)
            return
        if event_type == "final":
            text = first_alternative_text(response.final.alternatives)
            if text:
                self.final_segments.append(text)
                self._publish_final()
            return
        if event_type == "final_refinement":
            text = first_alternative_text(response.final_refinement.normalized_text.alternatives)
            if text:
                if self.final_segments:
                    self.final_segments[-1] = text
                else:
                    self.final_segments.append(text)
                self._publish_final()

    def _set_partial(self, partial: str) -> None:
        base = " ".join(segment for segment in self.final_segments if segment)
        self.session.partial = (f"{base} {partial}".strip() if partial else base)[:MAX_TEXT_CHARS]

    def _publish_final(self) -> None:
        self.session.final_text = " ".join(segment for segment in self.final_segments if segment).strip()[:MAX_TEXT_CHARS]
        self.session.partial = self.session.final_text


@dataclass
class VoiceAssistantSession:
    active: bool = False
    status: str = "idle"
    started_at: float = 0.0
    last_event: str = ""
    error: str = ""
    model: str = ""
    voice: str = ""


class NativeVoiceAssistant:
    def __init__(self) -> None:
        self.session = VoiceAssistantSession()
        self.lock = threading.RLock()
        self.stop_event = threading.Event()
        self.thread: threading.Thread | None = None
        self._owns_audio = False
        self._audio_closed = completed_event()

    def status(self) -> dict[str, Any]:
        with self.lock:
            return {
                "ok": True,
                "active": self.session.active,
                "status": self.session.status,
                "startedAt": self.session.started_at,
                "lastEvent": self.session.last_event,
                "error": self.session.error,
                "model": self.session.model or YANDEX_REALTIME_MODEL,
                "voice": self.session.voice or YANDEX_REALTIME_VOICE,
            }

    def start(self) -> dict[str, Any]:
        with self.lock:
            if self.session.active:
                return self.status()
            if pyaudio is None:
                return {"ok": False, "error": "pyaudiowpatch is not installed."}
            if websockets is None:
                return {"ok": False, "active": False, "error": "Install websockets."}

            yandex_realtime_auth_header()
            yandex_realtime_model_uri()
            if not AUDIO_GATE.acquire(blocking=False):
                return {"ok": False, "active": False, "error": "Another voice session is using audio."}
            self._owns_audio = True
            self.stop_event.clear()
            self.session = VoiceAssistantSession(
                active=True,
                status="starting",
                started_at=time.time(),
                model=YANDEX_REALTIME_MODEL,
                voice=YANDEX_REALTIME_VOICE,
            )
            self.thread = threading.Thread(target=self._run_thread, daemon=True)
            try:
                self.thread.start()
            except Exception:
                self._finish("error", safe_error("Audio thread"))
                raise
            return self.status()

    def stop(self) -> dict[str, Any]:
        self.stop_event.set()
        with self.lock:
            if self.session.active:
                self.session.status = "stopping"
        return self.status()

    def toggle(self) -> dict[str, Any]:
        if self.status().get("active"):
            return self.stop()
        return self.start()

    def _set_status(self, status: str, last_event: str = "", error: str = "") -> None:
        with self.lock:
            self.session.status = status
            if last_event:
                self.session.last_event = last_event
            if error:
                self.session.error = error

    def _finish(self, status: str = "idle", error: str = "") -> None:
        with self.lock:
            if self._owns_audio:
                self._owns_audio = False
                AUDIO_GATE.release()
            self.session.active = False
            self.session.status = status
            if error:
                self.session.error = error

    def _run_thread(self) -> None:
        error = ""
        try:
            asyncio.run(self._run())
        except Exception:
            error = safe_error("Realtime assistant")
        finally:
            self._audio_closed.wait()
            self._finish("error" if error else "idle", error)

    async def _run(self) -> None:
        auth_header = yandex_realtime_auth_header()
        model_uri = yandex_realtime_model_uri()
        yandex_url = f"{YANDEX_REALTIME_ENDPOINT}?model={quote(model_uri, safe='')}"

        audio = None
        input_stream = None
        output_stream = None
        ws = None
        try:
            if self.stop_event.is_set():
                return
            self._set_status("connecting")
            ws = await yandex_realtime_connect(yandex_url, {"Authorization": auth_header})
            if self.stop_event.is_set():
                return
            self._audio_closed.clear()
            audio = pyaudio.PyAudio()
            input_kwargs: dict[str, Any] = {
                "format": pyaudio.paInt16,
                "channels": 1,
                "rate": 16000,
                "input": True,
                "frames_per_buffer": 1024,
            }
            if VOICE_MIC_DEVICE_INDEX.strip():
                input_kwargs["input_device_index"] = int(VOICE_MIC_DEVICE_INDEX)

            input_stream = audio.open(**input_kwargs)
            output_stream = audio.open(
                format=pyaudio.paInt16,
                channels=1,
                rate=16000,
                output=True,
                frames_per_buffer=1024,
            )

            await ws.send(json.dumps(self._session_config(model_uri), ensure_ascii=False))
            self._set_status("listening", "session.update")

            sender = asyncio.create_task(self._send_microphone(ws, input_stream))
            receiver = asyncio.create_task(self._receive_assistant(ws, output_stream))
            stopper = asyncio.create_task(self._wait_stop())
            done, pending = await asyncio.wait({sender, receiver, stopper}, return_when=asyncio.FIRST_COMPLETED)
            for task in pending:
                task.cancel()
            await asyncio.gather(*pending, return_exceptions=True)
            for task in done:
                task.result()
        finally:
            self.stop_event.set()
            if close_audio_resources(audio, input_stream, output_stream):
                self._audio_closed.set()
            else:
                self._set_status("stopping", error=safe_error("Audio shutdown"))
            if ws is not None:
                try:
                    await ws.close()
                except Exception:
                    pass

    def _session_config(self, model_uri: str) -> dict[str, Any]:
        return {
            "type": "session.update",
            "session": {
                "model": model_uri,
                "voice": YANDEX_REALTIME_VOICE,
                "role": "assistant",
                "audio": {
                    "input": {
                        "format": {"type": "audio/pcm", "rate": 16000},
                        "languages": ["ru-RU"],
                        "turn_detection": {
                            "type": "server_vad",
                            "threshold": 0.5,
                            "silence_duration_ms": 400,
                        },
                    },
                    "output": {
                        "format": {"type": "audio/pcm", "rate": 16000},
                        "voice": YANDEX_REALTIME_VOICE,
                    },
                },
            },
        }

    async def _wait_stop(self) -> None:
        started = time.monotonic()
        while not self.stop_event.is_set() and time.monotonic() - started < MAX_SESSION_SECONDS:
            await asyncio.sleep(0.05)
        self.stop_event.set()

    async def _send_microphone(self, ws: Any, input_stream: Any) -> None:
        while not self.stop_event.is_set():
            # Poll available frames instead of leaving a blocking executor read alive on cancellation.
            if input_stream.get_read_available() < 1024:
                await asyncio.sleep(0.01)
                continue
            chunk = input_stream.read(1024, exception_on_overflow=False)
            payload = {
                "type": "input_audio_buffer.append",
                "audio": base64.b64encode(chunk).decode("ascii"),
            }
            await ws.send(json.dumps(payload))

    async def _receive_assistant(self, ws: Any, output_stream: Any) -> None:
        async for message in ws:
            if isinstance(message, bytes):
                await self._play_audio(output_stream, message)
                self._set_status("speaking", "binary_audio")
                continue

            event = json.loads(str(message))
            event_type = str(event.get("type", "event"))[:80]
            self._set_status(self._status_for_event(event_type), event_type)
            if event_type == "response.output_audio.delta" and event.get("delta"):
                await self._play_audio(output_stream, base64.b64decode(str(event["delta"])))
            if event_type == "error":
                raise RuntimeError(safe_error("Realtime response"))

    async def _play_audio(self, output_stream: Any, data: bytes) -> None:
        for offset in range(0, len(data), 3200):
            if self.stop_event.is_set():
                return
            output_stream.write(data[offset:offset + 3200])
            await asyncio.sleep(0)

    def _status_for_event(self, event_type: str) -> str:
        if "audio" in event_type or "assistant" in event_type:
            return "speaking"
        if event_type in {"response.done", "input_audio_buffer.speech_stopped"}:
            return "listening"
        return "listening"


dictation = DictationService()
assistant = NativeVoiceAssistant()


def dispatch(method: str, path: str) -> tuple[int, dict[str, Any]]:
    """Small testable API surface; all audio/network actions require explicit POST."""
    if method == "GET":
        if path == "/health":
            return 200, {"ok": True, "service": "designops-voice", "port": PORT,
                         "dictationMode": "speechkit", "audioInstalled": pyaudio is not None,
                         "speechkitInstalled": speechkit_imports_ready(), "realtimeInstalled": websockets is not None}
        if path == "/dictation/partial":
            return 200, dictation.partial()
        if path == "/assistant/status":
            return 200, assistant.status()
    if method == "POST":
        routes = {"/dictation/start": dictation.start, "/dictation/stop": dictation.stop,
                  "/assistant/start": assistant.start, "/assistant/stop": assistant.stop,
                  "/assistant/toggle": assistant.toggle}
        if path in routes:
            try:
                result = routes[path]()
                return (503 if "ok" not in result else 200), result
            except Exception:
                return 200, {"ok": False, "error": safe_error("Voice operation")}
    return 404, {"ok": False, "error": "Route not available in the Native voice sidecar."}


def request_allowed(headers: Any, method: str) -> bool:
    # Reject browser requests and DNS rebinding. No CORS permission is provided.
    if headers.get("Origin") is not None or headers.get("Sec-Fetch-Site") is not None:
        return False
    if headers.get("Host", "").lower() not in {f"127.0.0.1:{PORT}", f"localhost:{PORT}"}:
        return False
    return method != "POST" or headers.get("Content-Type", "").split(";", 1)[0].strip().lower() == "application/json"


class Handler(BaseHTTPRequestHandler):
    def setup(self) -> None:
        super().setup()
        self.connection.settimeout(3)

    def _handle(self, method: str) -> None:
        if not request_allowed(self.headers, method):
            self._respond(403, {"ok": False, "error": "Only local native clients are allowed."})
            return
        if method == "POST":
            try:
                length = int(self.headers.get("Content-Length", "0"))
                if length < 0 or length > 4096 or self.headers.get("Transfer-Encoding"):
                    raise ValueError()
                body = self.rfile.read(length)
                if length and not isinstance(json.loads(body), dict):
                    raise ValueError()
            except (ValueError, OSError):
                self._respond(400, {"ok": False, "error": "Expected a small JSON object."})
                return
        status, payload = dispatch(method, self.path)
        self._respond(status, payload)

    def _respond(self, status: int, payload: dict[str, Any]) -> None:
        body = json.dumps(payload, ensure_ascii=False).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self) -> None:
        self._handle("GET")

    def do_POST(self) -> None:
        self._handle("POST")

    def log_message(self, *_args: Any) -> None:
        pass  # No request URLs, provider exceptions or transcripts in logs.


class LocalServer(ThreadingHTTPServer):
    daemon_threads = True

    def handle_error(self, *_args: Any) -> None:
        pass


def main() -> None:
    if not 1024 <= PORT <= 65535:
        raise SystemExit("VOICE_BACKEND_PORT must be between 1024 and 65535.")
    if "--check" in sys.argv:
        print(json.dumps(dispatch("GET", "/health")[1]))
        return
    server = LocalServer((HOST, PORT), Handler)
    print(f"DesignOps optional voice sidecar: http://{HOST}:{PORT}; microphone is idle.")
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()
        dictation.stop()
        assistant.stop()
        if assistant.thread:
            assistant.thread.join(timeout=3)
        if speechkit_channel is not None:
            speechkit_channel.close()


if __name__ == "__main__":
    main()
