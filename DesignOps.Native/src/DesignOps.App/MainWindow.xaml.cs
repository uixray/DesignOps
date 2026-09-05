using System.ComponentModel;
using System.Windows;
using DesignOps.Core.Contracts;
using DesignOps.Core.Typography;
using DesignOps.Windows.Services;

namespace DesignOps.App;

public partial class MainWindow : Window
{
    internal const string ExampleText = "Мы \"делаем\" - интерфейсы...\n\nВ макете важны детали: кавычки, тире и пробелы.\n\nСсылка останется прежней:\nhttps://example.com/design?size=10&mode=preview";
    private readonly ITypographyService _typography;
    private readonly ITextCopyService? _clipboard;
    private readonly Action _openSettings;
    private bool _ready;
    private bool _currentResult;
    private bool _allowClose;
    private CancellationTokenSource? _copyCancellation;

    public MainWindow(ITypographyService typography, ITextCopyService? clipboard, Action openSettings, TypographyProfile profile)
    {
        _typography = typography;
        _clipboard = clipboard;
        _openSettings = openSettings;
        InitializeComponent();
        ProfileBox.SelectedIndex = profile == TypographyProfile.English ? 1 : 0;
        _ready = true;
    }

    public TypographyProfile SelectedProfile => ProfileBox.SelectedIndex == 1 ? TypographyProfile.English : TypographyProfile.Russian;
    internal string PreviewText => ResultText.Text;

    public void SetProfile(TypographyProfile profile) => ProfileBox.SelectedIndex = profile == TypographyProfile.English ? 1 : 0;

    public void SetRuntimeStatus(string shortcut, bool paused, bool hotkeyAvailable, string? notice)
    {
        ShortcutText.Text = paused ? "Горячая клавиша на паузе · Окно доступно через значок в трее"
            : hotkeyAvailable ? $"{shortcut} — открыть DesignOps · Закрытие окна сворачивает приложение в трей"
            : "Горячая клавиша недоступна · Окно доступно через значок в трее";
        AppNotice.Text = notice ?? string.Empty;
        AppNoticePanel.Visibility = string.IsNullOrWhiteSpace(notice) ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void LoadExampleAndTransform()
    {
        SourceText.Text = ExampleText;
        Transform();
    }

    internal bool CheckPreviewTransitionsForSmoke()
    {
        var rendered = _currentResult && CopyButton.IsEnabled;
        SourceText.Text += " ";
        var staleSource = !_currentResult && !CopyButton.IsEnabled;
        LoadExampleAndTransform();
        ProfileBox.SelectedIndex = 1;
        var staleProfile = !_currentResult && !CopyButton.IsEnabled;
        Transform();
        var englishRendered = _currentResult && CopyButton.IsEnabled;
        ProfileBox.SelectedIndex = 0;
        Transform();
        return rendered && staleSource && staleProfile && englishRendered;
    }

    private void Source_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!_ready) return;
        SourceHint.Visibility = SourceText.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        SourceCount.Text = $"{SourceText.Text.Length:N0} символов";
        InvalidatePreview();
    }

    private void Profile_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_ready) InvalidatePreview();
    }

    private void InvalidatePreview()
    {
        _currentResult = false;
        CopyButton.IsEnabled = false;
        TransformButton.IsEnabled = !string.IsNullOrWhiteSpace(SourceText.Text) && _copyCancellation is null;
        if (ResultText.Text.Length > 0) ResultStatus.Text = "Текст изменился — обработайте его снова";
        FeedbackText.Text = "Текст обрабатывается на этом компьютере.";
    }

    private void Transform_Click(object sender, RoutedEventArgs e) => Transform();

    private void Transform()
    {
        if (string.IsNullOrWhiteSpace(SourceText.Text)) return;
        if (SourceText.Text.Length > 200000)
        {
            FeedbackText.Text = "Обработайте текст частями до 200 000 символов. Исходный текст сохранён целиком.";
            return;
        }
        try
        {
            var result = _typography.Transform(SourceText.Text, new TypographyOptions(SelectedProfile));
            ResultText.Text = result.Text;
            ResultHint.Visibility = result.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _currentResult = true;
            CopyButton.IsEnabled = _clipboard is not null && result.Text.Length > 0;
            ResultStatus.Text = result.Changed ? "Типографика обновлена · Проверьте результат" : "Изменения не потребовались";
            FeedbackText.Text = result.Warnings.Count > 0 ? string.Join(" ", result.Warnings)
                : "Результат готов. Скопируйте его, когда закончите проверку.";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            _currentResult = false;
            CopyButton.IsEnabled = false;
            FeedbackText.Text = "Не удалось обработать текст. Попробуйте сократить его и повторить.";
        }
    }

    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (!_currentResult || _clipboard is null || _copyCancellation is not null) return;
        var copiedText = ResultText.Text;
        using var cancellation = new CancellationTokenSource();
        _copyCancellation = cancellation;
        CopyButton.IsEnabled = false;
        TransformButton.IsEnabled = false;
        CancelCopyButton.Visibility = Visibility.Visible;
        FeedbackText.Text = "Копирование…";
        try
        {
            var result = await _clipboard.CopyAsync(copiedText, cancellation.Token);
            FeedbackText.Text = result switch
            {
                CopyTextResult.Copied => "Результат скопирован. Вставьте его в нужное приложение.",
                CopyTextResult.Cancelled => "Копирование отменено.",
                _ => "Буфер обмена недоступен. Повторите копирование или выделите результат и нажмите Ctrl+C."
            };
        }
        finally
        {
            _copyCancellation = null;
            CancelCopyButton.Visibility = Visibility.Collapsed;
            CopyButton.IsEnabled = _currentResult && ResultText.Text.Length > 0;
            TransformButton.IsEnabled = !string.IsNullOrWhiteSpace(SourceText.Text);
        }
    }

    private void CancelCopy_Click(object sender, RoutedEventArgs e) => _copyCancellation?.Cancel();
    private void Example_Click(object sender, RoutedEventArgs e) => SourceText.Text = ExampleText;
    private void Settings_Click(object sender, RoutedEventArgs e) => _openSettings();

    internal void CloseForShutdown()
    {
        _copyCancellation?.Cancel();
        _allowClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            _copyCancellation?.Cancel();
            Hide();
        }
        base.OnClosing(e);
    }
}
