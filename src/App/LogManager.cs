namespace WC3LanGame.App;

internal enum LogLevel { Info, Success, Warning, Error }

internal sealed class LogManager
{
    private const int MaxLogLines = 500;
    private const int RemovedLinesCount = 100;

    private readonly RichTextBox _richTextBox;
    private readonly ToolStripStatusLabel _statusLabel;

    public LogManager(RichTextBox richTextBox, ToolStripStatusLabel statusLabel)
    {
        _richTextBox = richTextBox;
        _statusLabel = statusLabel;
    }

    public void Log(string message, LogLevel level = LogLevel.Info)
    {
        FileLog.Write(message);

        if (_richTextBox.IsDisposed)
            return;

        if (_richTextBox.Lines.Length > MaxLogLines)
            RemoveOldestLines();

        var palette = ThemePalette.Current;
        var color = level switch
        {
            LogLevel.Success => palette.LogSuccess,
            LogLevel.Warning => palette.LogWarning,
            LogLevel.Error => palette.LogError,
            _ => _richTextBox.ForeColor
        };

        _richTextBox.SelectionStart = _richTextBox.TextLength;
        _richTextBox.SelectionLength = 0;
        _richTextBox.SelectionColor = color;
        _richTextBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        _richTextBox.ScrollToCaret();

        _statusLabel.Text = message.Replace("&", "&&"); // a single ampersand marks a keyboard shortcut
    }

    private void RemoveOldestLines()
    {
        // A read-only text box ignores changes of the selected text
        _richTextBox.ReadOnly = false;
        _richTextBox.Select(0, _richTextBox.Lines.Take(RemovedLinesCount).Sum(line => line.Length + 1));
        _richTextBox.SelectedText = "";
        _richTextBox.ReadOnly = true;
    }
}
