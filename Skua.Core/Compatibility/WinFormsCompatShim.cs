// Cross-platform compatibility shim so Windows-authored Skua community scripts
// (including CoreBots.cs) compile and run cleanly on macOS/Linux without modification.
using System;
using System.Collections.Generic;
using System.Drawing;

namespace System.Windows.Forms
{
    public delegate void MethodInvoker();
    public delegate void PaintEventHandler(object? sender, PaintEventArgs e);

    public enum DialogResult { None = 0, OK = 1, Cancel = 2, Abort = 3, Retry = 4, Ignore = 5, Yes = 6, No = 7 }
    public enum FormStartPosition { Manual = 0, CenterScreen = 1, WindowsDefaultLocation = 2, WindowsDefaultBounds = 3, CenterParent = 4 }
    public enum FormBorderStyle { None = 0, FixedSingle = 1, Fixed3D = 2, FixedDialog = 3, Sizable = 4, FixedToolWindow = 5, SizableToolWindow = 6 }
    public enum DockStyle { None = 0, Top = 1, Bottom = 2, Left = 3, Right = 4, Fill = 5 }
    public enum ProgressBarStyle { Blocks = 0, Continuous = 1, Marquee = 2 }
    public enum MessageBoxButtons { OK = 0, OKCancel = 1, AbortRetryIgnore = 2, YesNoCancel = 3, YesNo = 4, RetryCancel = 5 }
    public enum MessageBoxIcon { None = 0, Hand = 16, Stop = 16, Error = 16, Question = 32, Exclamation = 48, Warning = 48, Asterisk = 64, Information = 64 }
    public enum MessageBoxDefaultButton { Button1 = 0, Button2 = 256, Button3 = 512 }
    public enum Keys { None = 0, Enter = 13, Escape = 27, Space = 32, Tab = 9, Back = 8, Delete = 46, Shift = 65536, Control = 131072, Alt = 262144 }

    public class PaintEventArgs : EventArgs
    {
        public Rectangle ClipRectangle { get; }
        public PaintEventArgs(Rectangle clipRect) => ClipRectangle = clipRect;
    }

    public class Control : IDisposable
    {
        public string Text { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public Size Size { get; set; }
        public Point Location { get; set; }
        public int Width { get => Size.Width; set => Size = new Size(value, Size.Height); }
        public int Height { get => Size.Height; set => Size = new Size(Size.Width, value); }
        public DockStyle Dock { get; set; }
        public Color ForeColor { get; set; }
        public Color BackColor { get; set; }
        public bool Visible { get; set; } = true;
        public bool Enabled { get; set; } = true;
        public object? Tag { get; set; }
        public bool InvokeRequired => false;
        public ControlCollection Controls { get; } = new();

        public event EventHandler? Click;
        public event PaintEventHandler? Paint;

        public void Show() { Visible = true; }
        public void Hide() { Visible = false; }
        public void Refresh() { }
        public void Invalidate() { }
        public object? Invoke(Delegate method, params object[] args) => method?.DynamicInvoke(args);
        public IAsyncResult BeginInvoke(Delegate method, params object[] args)
        {
            method?.DynamicInvoke(args);
            return System.Threading.Tasks.Task.CompletedTask;
        }
        protected void OnClick(EventArgs e) => Click?.Invoke(this, e);
        protected void OnPaint(PaintEventArgs e) => Paint?.Invoke(this, e);
        public virtual void Dispose() { }
    }

    public class ControlCollection : List<Control> { }

    public class Form : Control
    {
        public FormStartPosition StartPosition { get; set; }
        public FormBorderStyle FormBorderStyle { get; set; }
        public bool MaximizeBox { get; set; } = true;
        public bool MinimizeBox { get; set; } = true;
        public bool TopMost { get; set; }
        public bool ShowInTaskbar { get; set; } = true;
        public DialogResult DialogResult { get; set; }

        public event EventHandler? Load;
        public event EventHandler? Shown;
        public event EventHandler? FormClosed;

        public void Close() { FormClosed?.Invoke(this, EventArgs.Empty); }
        public DialogResult ShowDialog()
        {
            Load?.Invoke(this, EventArgs.Empty);
            Shown?.Invoke(this, EventArgs.Empty);
            return DialogResult;
        }
        internal void RaiseShown()
        {
            Load?.Invoke(this, EventArgs.Empty);
            Shown?.Invoke(this, EventArgs.Empty);
        }
    }

    public class ProgressBar : Control
    {
        public int Minimum { get; set; } = 0;
        public int Maximum { get; set; } = 100;
        public int Value { get; set; } = 0;
        public int Step { get; set; } = 10;
        public ProgressBarStyle Style { get; set; }
        public void PerformStep() => Value = Math.Min(Maximum, Value + Step);
    }

    public class Label : Control { }
    public class Button : Control { public DialogResult DialogResult { get; set; } }
    public class TextBox : Control { public bool Multiline { get; set; } public bool ReadOnly { get; set; } }
    public class RichTextBox : TextBox { public void AppendText(string text) => Text += text; }
    public class Panel : Control { }
    public class CheckBox : Control { public bool Checked { get; set; } }
    public class ComboBox : Control { public List<object> Items { get; } = new(); public int SelectedIndex { get; set; } = -1; public object? SelectedItem { get; set; } }
    public class ListBox : Control { public List<object> Items { get; } = new(); public int SelectedIndex { get; set; } = -1; public object? SelectedItem { get; set; } }

    public static class Application
    {
        public static void Run(Form mainForm)
        {
            mainForm?.RaiseShown();
        }
        public static void DoEvents() { }
        public static void Exit() { }
        public static void EnableVisualStyles() { }
        public static void SetCompatibleTextRenderingDefault(bool defaultValue) { }
    }

    public static class MessageBox
    {
        private static DialogResult DefaultResultFor(MessageBoxButtons buttons) => buttons switch
        {
            MessageBoxButtons.YesNo or MessageBoxButtons.YesNoCancel => DialogResult.Yes,
            MessageBoxButtons.RetryCancel => DialogResult.Retry,
            _ => DialogResult.OK
        };

        public static DialogResult Show(string text) => DialogResult.OK;
        public static DialogResult Show(string text, string caption) => DialogResult.OK;
        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons) => DefaultResultFor(buttons);
        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon) => DefaultResultFor(buttons);
        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton) => DefaultResultFor(buttons);
    }

    public static class Clipboard
    {
        private static string _text = string.Empty;
        public static string GetText() => _text;
        public static void SetText(string text) => _text = text ?? string.Empty;
        public static bool ContainsText() => !string.IsNullOrEmpty(_text);
    }

    public static class SendKeys
    {
        public static void Send(string keys) { }
        public static void SendWait(string keys) { }
    }

    public class Timer : IDisposable
    {
        public int Interval { get; set; } = 100;
        public bool Enabled { get; set; }
#pragma warning disable CS0067
        public event EventHandler? Tick;
#pragma warning restore CS0067
        public void Start() => Enabled = true;
        public void Stop() => Enabled = false;
        public void Dispose() => Stop();
    }

    public class OpenFileDialog : IDisposable
    {
        public string Filter { get; set; } = string.Empty;
        public string InitialDirectory { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public DialogResult ShowDialog() => DialogResult.Cancel;
        public void Dispose() { }
    }

    public class SaveFileDialog : OpenFileDialog { }

    public class FolderBrowserDialog : IDisposable
    {
        public string Description { get; set; } = string.Empty;
        public string SelectedPath { get; set; } = string.Empty;
        public DialogResult ShowDialog() => DialogResult.Cancel;
        public void Dispose() { }
    }
}
