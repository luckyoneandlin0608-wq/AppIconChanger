using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("App Icon Changer / 应用图标更换器")]
[assembly: AssemblyDescription("Native WinForms GUI shell for App Icon Changer")]
[assembly: AssemblyCompany("AppIconChanger")]
[assembly: AssemblyProduct("App Icon Changer / 应用图标更换器")]
[assembly: AssemblyVersion("0.3.2.0")]
[assembly: AssemblyFileVersion("0.3.2.0")]

internal sealed class RuntimeContext : IDisposable
{
    private readonly string tempRoot;
    private bool disposed;

    private RuntimeContext(string root)
    {
        tempRoot = root;
    }

    public string TempRoot
    {
        get { return tempRoot; }
    }

    public string IconStore
    {
        get
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(local))
            {
                local = tempRoot;
            }
            return Path.Combine(local, "AppIconChanger", "Icons");
        }
    }

    public static RuntimeContext Create()
    {
        string root = Path.Combine(Path.GetTempPath(), "AppIconChanger-NativeGui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return new RuntimeContext(root);
    }

    public string ResolveWindowIconPath()
    {
        List<string> candidates = new List<string>();
        string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
        if (!string.IsNullOrWhiteSpace(exeDir))
        {
            candidates.Add(Path.Combine(exeDir, "Resources", "ProductIcon.ico"));
        }

        string installDir = GetInstalledDir();
        if (!string.IsNullOrWhiteSpace(installDir))
        {
            candidates.Add(Path.Combine(installDir, "Resources", "ProductIcon.ico"));
        }

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public string ResolveUiFontPath()
    {
        List<string> candidates = new List<string>();
        string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
        if (!string.IsNullOrWhiteSpace(exeDir))
        {
            candidates.Add(Path.Combine(exeDir, "Resources", "Fonts", "MaoKenTangYuan.ttf"));
        }

        string installDir = GetInstalledDir();
        if (!string.IsNullOrWhiteSpace(installDir))
        {
            candidates.Add(Path.Combine(installDir, "Resources", "Fonts", "MaoKenTangYuan.ttf"));
        }

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public string GetInstalledDir()
    {
        try
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\AppIconChanger", false))
            {
                if (key != null)
                {
                    string value = key.GetValue("InstallLocation") as string;
                    if (!string.IsNullOrWhiteSpace(value) && Directory.Exists(value))
                    {
                        return Path.GetFullPath(value);
                    }
                }
            }
        }
        catch
        {
        }

        string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
        if (!string.IsNullOrWhiteSpace(exeDir) && File.Exists(Path.Combine(exeDir, "AppIconChanger.exe")))
        {
            return exeDir;
        }

        return null;
    }

    public static string QuoteArg(string value)
    {
        if (value == null)
        {
            return "\"\"";
        }

        StringBuilder builder = new StringBuilder();
        builder.Append('"');
        int backslashes = 0;
        foreach (char ch in value)
        {
            if (ch == '\\')
            {
                backslashes++;
            }
            else if (ch == '"')
            {
                builder.Append('\\', backslashes * 2 + 1);
                builder.Append('"');
                backslashes = 0;
            }
            else
            {
                builder.Append('\\', backslashes);
                builder.Append(ch);
                backslashes = 0;
            }
        }

        builder.Append('\\', backslashes * 2);
        builder.Append('"');
        return builder.ToString();
    }

    private static void TryDeleteDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return;
        }

        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Directory.Delete(path, true);
                return;
            }
            catch
            {
                Thread.Sleep(150);
            }
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        TryDeleteDirectory(tempRoot);
    }
}
internal sealed class BackupListItem
{
    public readonly string Folder;
    public readonly string BackupType;
    public readonly bool HasRuntimeAssets;
    public readonly string Display;

    public BackupListItem(string folder, string backupType, bool hasRuntimeAssets, string display)
    {
        Folder = folder;
        BackupType = backupType;
        HasRuntimeAssets = hasRuntimeAssets;
        Display = display;
    }

    public override string ToString()
    {
        return Display;
    }
}

internal static class UiPaint
{
    public static int Scale(Control control, int logicalValue)
    {
        return NativeDpiService.ScaleLogical(control, logicalValue);
    }

    public static Color ResolveBackColor(Control control)
    {
        Control current = control == null ? null : control.Parent;
        while (current != null)
        {
            SoftCardPanel soft = current as SoftCardPanel;
            if (soft != null)
            {
                return soft.FillColor;
            }
            if (current.BackColor.A == 255)
            {
                return current.BackColor;
            }
            current = current.Parent;
        }

        return Color.FromArgb(255, 245, 250);
    }

    public static GraphicsPath CreateRoundRect(Rectangle rect, int radius)
    {
        int safeRadius = Math.Max(1, Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2));
        int diameter = Math.Max(2, safeRadius * 2);
        GraphicsPath path = new GraphicsPath();
        path.AddArc(rect.Left, rect.Top, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Top, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal sealed class SoftCardPanel : TableLayoutPanel
{
    public Color FillColor = Color.FromArgb(255, 253, 255);
    public Color FillColor2 = Color.Empty;
    public Color BorderColor = Color.FromArgb(247, 209, 229);
    public Color ShadowColor = Color.FromArgb(28, 220, 155, 190);
    public int Radius = 18;

    public SoftCardPanel()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = FillColor;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        Color parentColor = Color.FromArgb(248, 241, 253);
        if (Parent != null && Parent.BackColor.A == 255)
        {
            parentColor = Parent.BackColor;
        }
        e.Graphics.Clear(parentColor);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        int rightInset = UiPaint.Scale(this, 4);
        int bottomInset = UiPaint.Scale(this, 5);
        Rectangle rect = new Rectangle(0, 0, ClientSize.Width - rightInset, ClientSize.Height - bottomInset);
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        Rectangle shadowRect = rect;
        shadowRect.Offset(UiPaint.Scale(this, 2), UiPaint.Scale(this, 3));
        using (GraphicsPath shadowPath = UiPaint.CreateRoundRect(shadowRect, UiPaint.Scale(this, Radius)))
        using (SolidBrush shadowBrush = new SolidBrush(ShadowColor))
        {
            e.Graphics.FillPath(shadowBrush, shadowPath);
        }

        using (GraphicsPath path = UiPaint.CreateRoundRect(rect, UiPaint.Scale(this, Radius)))
        using (Pen pen = new Pen(BorderColor, UiPaint.Scale(this, 1)))
        {
            if (!FillColor2.IsEmpty)
            {
                using (LinearGradientBrush brush = new LinearGradientBrush(rect, FillColor, FillColor2, 0F))
                {
                    e.Graphics.FillPath(brush, path);
                }
            }
            else
            {
                using (SolidBrush brush = new SolidBrush(FillColor))
                {
                    e.Graphics.FillPath(brush, path);
                }
            }
            e.Graphics.DrawPath(pen, path);
        }
    }
}

internal sealed class SoftButton : Button
{
    public bool PrimaryStyle;
    private bool hover;
    private bool pressed;

    public SoftButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hover = false;
        pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        pressed = true;
        Invalidate();
        base.OnMouseDown(mevent);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        pressed = false;
        Invalidate();
        base.OnMouseUp(mevent);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(UiPaint.ResolveBackColor(this));
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        Color border;
        Color text;
        using (GraphicsPath path = UiPaint.CreateRoundRect(rect, UiPaint.Scale(this, 14)))
        {
            if (PrimaryStyle)
            {
                Color start = pressed ? Color.FromArgb(218, 103, 166) : hover ? Color.FromArgb(255, 145, 190) : Color.FromArgb(250, 123, 177);
                Color end = pressed ? Color.FromArgb(112, 94, 205) : hover ? Color.FromArgb(153, 132, 244) : Color.FromArgb(137, 118, 232);
                using (LinearGradientBrush brush = new LinearGradientBrush(rect, start, end, 0F))
                {
                    e.Graphics.FillPath(brush, path);
                }
                border = Color.FromArgb(232, 185, 228);
                text = Color.White;
            }
            else
            {
                Color fill = pressed ? Color.FromArgb(244, 232, 252) : hover ? Color.FromArgb(255, 243, 250) : Color.FromArgb(255, 252, 255);
                using (SolidBrush brush = new SolidBrush(fill))
                {
                    e.Graphics.FillPath(brush, path);
                }
                border = hover ? Color.FromArgb(238, 184, 223) : Color.FromArgb(226, 213, 241);
                text = Color.FromArgb(64, 53, 82);
            }

            using (Pen pen = new Pen(border, UiPaint.Scale(this, 1)))
            {
                e.Graphics.DrawPath(pen, path);
            }
        }

        TextRenderer.DrawText(e.Graphics, Text, Font, rect, Enabled ? text : SystemColors.GrayText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

internal enum ChromeGlyph
{
    Minimize,
    Heart,
    Close
}

internal sealed class ChromeButton : Button
{
    private bool hover;
    private bool pressed;

    public ChromeGlyph Glyph { get; private set; }

    public ChromeButton(ChromeGlyph glyph)
    {
        Glyph = glyph;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
        TabStop = false;
        Text = string.Empty;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hover = false;
        pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        pressed = true;
        Invalidate();
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        pressed = false;
        Invalidate();
        base.OnMouseUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(UiPaint.ResolveBackColor(this));
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        e.Graphics.CompositingQuality = CompositingQuality.HighQuality;

        Rectangle rect = new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        if (rect.Width <= 0 || rect.Height <= 0) return;

        bool closeStyle = Glyph == ChromeGlyph.Close;
        Color border;
        Color glyphColor;
        using (GraphicsPath buttonPath = UiPaint.CreateRoundRect(rect, UiPaint.Scale(this, 14)))
        {
            if (closeStyle)
            {
                Color start = pressed ? Color.FromArgb(211, 96, 158) : hover ? Color.FromArgb(255, 137, 184) : Color.FromArgb(239, 112, 174);
                Color end = pressed ? Color.FromArgb(123, 92, 199) : hover ? Color.FromArgb(172, 126, 232) : Color.FromArgb(146, 104, 217);
                using (LinearGradientBrush brush = new LinearGradientBrush(rect, start, end, 0F))
                {
                    e.Graphics.FillPath(brush, buttonPath);
                }
                border = Color.FromArgb(230, 177, 220);
                glyphColor = Color.White;
            }
            else
            {
                Color fill = pressed ? Color.FromArgb(244, 231, 250) : hover ? Color.FromArgb(255, 240, 249) : Color.FromArgb(255, 252, 255);
                using (SolidBrush brush = new SolidBrush(fill))
                {
                    e.Graphics.FillPath(brush, buttonPath);
                }
                border = hover ? Color.FromArgb(236, 176, 216) : Color.FromArgb(224, 207, 238);
                glyphColor = hover ? Color.FromArgb(188, 75, 137) : Color.FromArgb(88, 54, 94);
            }

            using (Pen borderPen = new Pen(border, Math.Max(1F, DeviceDpi / 96F)))
            {
                e.Graphics.DrawPath(borderPen, buttonPath);
            }
        }

        DrawGlyph(e.Graphics, glyphColor);
    }

    private void DrawGlyph(Graphics graphics, Color color)
    {
        float scale = Math.Max(1F, DeviceDpi / 96F);
        float stroke = Math.Max(1.45F, 1.55F * scale);
        RectangleF bounds = GetGlyphBounds();
        using (Pen pen = new Pen(color, stroke))
        {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;

            if (Glyph == ChromeGlyph.Minimize)
            {
                float y = bounds.Top + bounds.Height / 2F;
                graphics.DrawLine(pen, bounds.Left, y, bounds.Right, y);
                return;
            }

            if (Glyph == ChromeGlyph.Close)
            {
                graphics.DrawLine(pen, bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
                graphics.DrawLine(pen, bounds.Right, bounds.Top, bounds.Left, bounds.Bottom);
                return;
            }

            float left = bounds.Left;
            float top = bounds.Top;
            float width = bounds.Width;
            float height = bounds.Height;
            float centerX = left + width * 0.5F;
            using (GraphicsPath heart = new GraphicsPath())
            {
                heart.StartFigure();
                heart.AddBezier(
                    centerX, top + height * 0.93F,
                    left + width * 0.44F, top + height * 0.86F,
                    left + width * 0.06F, top + height * 0.61F,
                    left + width * 0.06F, top + height * 0.32F);
                heart.AddBezier(
                    left + width * 0.06F, top + height * 0.32F,
                    left + width * 0.06F, top + height * 0.10F,
                    left + width * 0.34F, top + height * 0.02F,
                    centerX, top + height * 0.25F);
                heart.AddBezier(
                    centerX, top + height * 0.25F,
                    left + width * 0.66F, top + height * 0.02F,
                    left + width * 0.94F, top + height * 0.10F,
                    left + width * 0.94F, top + height * 0.32F);
                heart.AddBezier(
                    left + width * 0.94F, top + height * 0.32F,
                    left + width * 0.94F, top + height * 0.61F,
                    left + width * 0.56F, top + height * 0.86F,
                    centerX, top + height * 0.93F);
                heart.CloseFigure();
                graphics.DrawPath(pen, heart);
            }
        }
    }

    private RectangleF GetGlyphBounds()
    {
        float scale = Math.Max(1F, DeviceDpi / 96F);
        float width = Glyph == ChromeGlyph.Heart ? 14F * scale : Glyph == ChromeGlyph.Close ? 10F * scale : 12F * scale;
        float height = Glyph == ChromeGlyph.Heart ? 13F * scale : Glyph == ChromeGlyph.Close ? 10F * scale : 12F * scale;
        return new RectangleF(
            (ClientSize.Width - width) / 2F,
            (ClientSize.Height - height) / 2F,
            width,
            height);
    }

    internal RectangleF GetGlyphBoundsForSelfTest()
    {
        return GetGlyphBounds();
    }
}

internal sealed class SoftInputPanel : Panel
{
    public Color FillColor = Color.FromArgb(255, 252, 255);
    public Color BorderColor = Color.FromArgb(239, 199, 224);

    public SoftInputPanel()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = FillColor;
        Padding = new Padding(10, 7, 10, 3);
        Height = 36;
        MinimumSize = new Size(0, 36);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(UiPaint.ResolveBackColor(this));
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle rect = new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        using (GraphicsPath path = UiPaint.CreateRoundRect(rect, UiPaint.Scale(this, 12)))
        using (SolidBrush brush = new SolidBrush(FillColor))
        using (Pen pen = new Pen(BorderColor, UiPaint.Scale(this, 1)))
        {
            e.Graphics.FillPath(brush, path);
            e.Graphics.DrawPath(pen, path);
        }
    }
}

internal class DpiAwareDialogForm : Form
{
    public DpiAwareDialogForm()
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScroll = true;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        FitToWorkingArea();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        SuspendLayout();
        try
        {
            base.OnDpiChanged(e);
            if (!e.SuggestedRectangle.IsEmpty) Bounds = ConstrainToWorkingArea(e.SuggestedRectangle);
            FitToWorkingArea();
        }
        finally
        {
            ResumeLayout(true);
            Invalidate(true);
        }
    }

    private void FitToWorkingArea()
    {
        Rectangle working = Screen.FromControl(this).WorkingArea;
        int maxWidth = Math.Max(480, (int)Math.Floor(working.Width * 0.9D));
        int maxHeight = Math.Max(320, (int)Math.Floor(working.Height * 0.9D));
        MinimumSize = Size.Empty;
        MinimumSize = new Size(
            Math.Min(NativeDpiService.ScaleLogical(this, 560), maxWidth),
            Math.Min(NativeDpiService.ScaleLogical(this, 380), maxHeight));
        Size = new Size(Math.Min(Width, maxWidth), Math.Min(Height, maxHeight));
    }

    private static Rectangle ConstrainToWorkingArea(Rectangle suggested)
    {
        Rectangle working = Screen.FromRectangle(suggested).WorkingArea;
        int maxWidth = Math.Max(480, (int)Math.Floor(working.Width * 0.9D));
        int maxHeight = Math.Max(320, (int)Math.Floor(working.Height * 0.9D));
        int width = Math.Min(suggested.Width, maxWidth);
        int height = Math.Min(suggested.Height, maxHeight);
        int left = Math.Max(working.Left, Math.Min(suggested.Left, working.Right - width));
        int top = Math.Max(working.Top, Math.Min(suggested.Top, working.Bottom - height));
        return new Rectangle(left, top, width, height);
    }
}

internal sealed class NativeMainForm : Form
{
    private const int DwmWindowCornerPreference = 33;
    private const int DwmBorderColor = 34;
    private const int DwmCaptionColor = 35;
    private const int DwmTextColor = 36;
    private const int DwmRoundCorners = 2;
    private const int WmNcHitTest = 0x0084;
    private const int WmNcLeftButtonDown = 0x00A1;
    private const int HtCaption = 2;
    private const int HtLeft = 10;
    private const int HtRight = 11;
    private const int HtTop = 12;
    private const int HtTopLeft = 13;
    private const int HtTopRight = 14;
    private const int HtBottom = 15;
    private const int HtBottomLeft = 16;
    private const int HtBottomRight = 17;
    private const int WsThickFrame = 0x00040000;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int attributeValue, int attributeSize);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private static PrivateFontCollection softFontCollection;
    private static FontFamily softFontFamily;
    private static bool softFontLoadAttempted;
    private static readonly Color HintTextColor = Color.FromArgb(108, 78, 110);
    private static readonly Color DetectionHintTextColor = Color.FromArgb(102, 72, 105);
    private static readonly Color OptionReasonTextColor = Color.FromArgb(125, 70, 105);

    private readonly RuntimeContext runtime;
    private readonly bool storeMode;
    private readonly TextBox appBox;
    private readonly TextBox imageBox;
    private readonly TextBox logBox;
    private readonly TextBox rollbackBox;
    private readonly ListBox backupList;
    private readonly ComboBox backupTypeBox;
    private readonly Label detectionLabel;
    private readonly Label detectionTypeLabel;
    private readonly Label detectionMechanismLabel;
    private readonly Label detectionRiskLabel;
    private readonly Label detectionRecommendedLabel;
    private readonly Label detectionDisabledLabel;
    private readonly Label detectionEvidenceLabel;
    private readonly Label selectAllReasonLabel;
    private readonly Label exeOptionReasonLabel;
    private readonly Label runtimeOptionReasonLabel;
    private readonly Label experimentalOptionReasonLabel;
    private readonly Label statusLabel;
    private readonly CheckBox patchExeBox;
    private readonly CheckBox patchRuntimeBox;
    private readonly CheckBox refreshCacheBox;
    private readonly CheckBox selectAllBox;
    private readonly CheckBox experimentalAssetsBox;
    private readonly ComboBox experimentalDepthBox;
    private readonly CheckBox experimentalStoreBox;
    private readonly Button applyButton;
    private readonly Button precheckButton;
    private readonly Button diagnosticsButton;
    private readonly Button issuePackageButton;
    private readonly Button regressionCaseButton;
    private readonly Button fieldEvidenceButton;
    private readonly Button attachFieldEvidenceButton;
    private readonly Button mergeFieldEvidenceButton;
    private readonly Button validateFieldEvidenceButton;
    private readonly Button selfIconButton;
    private readonly Button rollbackLatestButton;
    private readonly Button rollbackSelectedButton;
    private readonly Button refreshBackupsButton;
    private readonly Button previewCleanupButton;
    private readonly Button cleanupBackupsButton;
    private readonly Button copyLogButton;
    private readonly Button openExeFolderButton;
    private readonly Button openIconFolderButton;
    private readonly Button backupManagerButton;
    private readonly Button managedAppsButton;
    private readonly Button languageButton;
    private readonly Label actionTitle;
    private readonly TableLayoutPanel primaryActionRow;
    private readonly TableLayoutPanel secondaryActionRow;
    private readonly TableLayoutPanel actionCard;
    private readonly TableLayoutPanel optionsCard;
    private readonly TableLayoutPanel optionsGrid;
    private readonly ChromeButton minimizeButton;
    private readonly ChromeButton maximizeButton;
    private readonly ChromeButton closeButton;
    private readonly TableLayoutPanel windowTitleBar;
    private readonly TableLayoutPanel chromeButtonPanel;
    private readonly ToolTip tips;
    private readonly TableLayoutPanel rootLayout;
    private readonly Panel contentPanel;
    private readonly TableLayoutPanel contentStack;
    private bool updatingOptionsFromDetection;
    private bool windowStateTransitionInProgress;
    private DetectionInfo lastDetectionInfo;
    private string lastDetectionPath = string.Empty;
    private string lastDetectionDepth = string.Empty;
    private string lastDetectionFingerprint = string.Empty;
    private int operationSequence;
    private string currentOperationId = "UI";

    private sealed class FieldEvidenceChoice
    {
        public readonly string Value;
        private readonly string text;

        public FieldEvidenceChoice(string value, string displayText)
        {
            Value = value;
            text = displayText;
        }

        public override string ToString()
        {
            return text;
        }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams parameters = base.CreateParams;
            parameters.Style |= WsThickFrame;
            return parameters;
        }
    }

    private sealed class FieldEvidenceAttachRequest
    {
        public string EvidencePath;
        public string Section;
        public string ItemId;
        public string ArtifactOrUrl;
    }

    public NativeMainForm(RuntimeContext runtimeContext)
    {
        runtime = runtimeContext;
        storeMode = NativeDistributionService.IsStoreMode;
        LoadSoftFont(runtime);
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = NativeLocalizationService.ProductName;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.None;
        MinimumSize = Size.Empty;
        Size = new Size(1220, 820);
        Font = NewBodyFont(9.5F, FontStyle.Regular);
        BackColor = Color.FromArgb(255, 245, 250);
        ForeColor = Color.FromArgb(54, 42, 62);

        string iconPath = runtime.ResolveWindowIconPath();
        if (!string.IsNullOrWhiteSpace(iconPath) && File.Exists(iconPath))
        {
            try
            {
                Icon = new Icon(iconPath);
            }
            catch
            {
            }
        }

        tips = new ToolTip();
        tips.AutoPopDelay = 10000;
        tips.InitialDelay = 350;
        tips.ReshowDelay = 100;
        tips.ShowAlways = true;

        rootLayout = new TableLayoutPanel();
        rootLayout.Dock = DockStyle.Fill;
        rootLayout.Padding = new Padding(18, 0, 18, 14);
        rootLayout.BackColor = BackColor;
        rootLayout.RowCount = 5;
        rootLayout.ColumnCount = 1;
        rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
        Controls.Add(rootLayout);

        windowTitleBar = NewWindowTitleBar();
        PictureBox titleIcon = new PictureBox();
        titleIcon.SizeMode = PictureBoxSizeMode.CenterImage;
        titleIcon.Dock = DockStyle.Fill;
        titleIcon.Margin = new Padding(0, 0, 8, 0);
        if (Icon != null)
        {
            titleIcon.Image = Icon.ToBitmap();
        }
        windowTitleBar.Controls.Add(titleIcon, 0, 0);
        AttachWindowDrag(titleIcon);

        Label windowTitle = new Label();
        windowTitle.Text = NativeLocalizationService.ProductName;
        windowTitle.Dock = DockStyle.Fill;
        windowTitle.TextAlign = ContentAlignment.MiddleLeft;
        windowTitle.Font = NewControlFont(9.5F, FontStyle.Regular);
        windowTitle.ForeColor = Color.FromArgb(88, 54, 94);
        windowTitleBar.Controls.Add(windowTitle, 1, 0);
        AttachWindowDrag(windowTitle);

        chromeButtonPanel = NewChromeButtonPanel();
        minimizeButton = NewChromeButton(ChromeGlyph.Minimize);
        minimizeButton.AccessibleName = NativeLocalizationService.Text("最小化", "Minimize");
        tips.SetToolTip(minimizeButton, NativeLocalizationService.Text("最小化", "Minimize"));
        minimizeButton.Click += delegate { WindowState = FormWindowState.Minimized; };
        chromeButtonPanel.Controls.Add(minimizeButton, 0, 0);
        maximizeButton = NewChromeButton(ChromeGlyph.Heart);
        maximizeButton.AccessibleName = NativeLocalizationService.Text("最大化或还原", "Maximize or restore");
        tips.SetToolTip(maximizeButton, NativeLocalizationService.Text("最大化或还原", "Maximize or restore"));
        maximizeButton.Click += delegate
        {
            ToggleWindowState();
        };
        chromeButtonPanel.Controls.Add(maximizeButton, 1, 0);
        closeButton = NewChromeButton(ChromeGlyph.Close);
        closeButton.AccessibleName = NativeLocalizationService.Text("关闭", "Close");
        tips.SetToolTip(closeButton, NativeLocalizationService.Text("关闭", "Close"));
        closeButton.Click += delegate { Close(); };
        chromeButtonPanel.Controls.Add(closeButton, 2, 0);
        windowTitleBar.Controls.Add(chromeButtonPanel, 2, 0);
        AttachWindowDrag(windowTitleBar);
        ApplyOpaqueSurface(windowTitleBar, BackColor);
        rootLayout.Controls.Add(windowTitleBar, 0, 0);

        TableLayoutPanel header = NewHeaderCard();
        PictureBox productIcon = new PictureBox();
        productIcon.SizeMode = PictureBoxSizeMode.CenterImage;
        productIcon.Margin = new Padding(0, 0, 14, 0);
        productIcon.Dock = DockStyle.Fill;
        if (Icon != null)
        {
            productIcon.Image = Icon.ToBitmap();
        }
        header.Controls.Add(productIcon, 0, 0);
        header.SetRowSpan(productIcon, 2);

        Label title = new Label();
        title.Text = "App Icon Changer";
        title.Font = NewTitleFont(24F, FontStyle.Regular);
        title.AutoSize = true;
        title.Margin = new Padding(0, 0, 0, 2);
        title.ForeColor = Color.FromArgb(70, 45, 76);
        header.Controls.Add(title, 1, 0);

        Label subtitle = NewHintLabel(storeMode
            ? NativeLocalizationService.Text(
                "Microsoft Store 安全模式：仅修改用户目录快捷方式和浏览器 PWA 图标；不申请管理员权限，不写入 EXE 或运行时资产。",
                "Microsoft Store safe mode: user shortcuts and browser PWA icons only; no elevation, EXE writes, or runtime-asset writes.")
            : NativeLocalizationService.Text(
                "先拖入桌面快捷方式，再选择图片；增强项用于任务栏和托盘图标。原生核心运行，不依赖 PowerShell 后端。",
                "Drop a desktop shortcut first, then choose an image. Enhanced options cover taskbar and tray icons. Native Core runs without a PowerShell backend."));
        subtitle.Margin = new Padding(1, 0, 0, 0);
        header.Controls.Add(subtitle, 1, 1);

        languageButton = NewButton(NativeLocalizationService.IsChinese ? "English" : "中文", 92, false);
        languageButton.Dock = DockStyle.Top;
        languageButton.Margin = new Padding(12, 4, 0, 0);
        tips.SetToolTip(languageButton, NativeLocalizationService.Text("切换界面语言；保存设置后重新启动本工具。", "Switch the interface language; the app restarts after saving the setting."));
        languageButton.Click += delegate { SwitchInterfaceLanguage(); };
        header.Controls.Add(languageButton, 2, 0);
        header.SetRowSpan(languageButton, 2);
        ApplyOpaqueSurface(header, ((SoftCardPanel)header).FillColor);
        rootLayout.Controls.Add(header, 0, 1);

        contentPanel = new Panel();
        contentPanel.Dock = DockStyle.Fill;
        contentPanel.AutoScroll = true;
        contentPanel.BackColor = BackColor;
        rootLayout.Controls.Add(contentPanel, 0, 3);

        contentStack = new TableLayoutPanel();
        contentStack.Dock = DockStyle.Top;
        contentStack.AutoSize = true;
        contentStack.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        contentStack.ColumnCount = 2;
        contentStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58F));
        contentStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));
        contentStack.Padding = new Padding(0, 0, 10, 0);
        contentStack.BackColor = BackColor;
        contentPanel.Controls.Add(contentStack);

        TableLayoutPanel targetCard = NewCard();
        targetCard.Dock = DockStyle.Fill;
        SetCardStyle(targetCard, Color.FromArgb(255, 253, 255), Color.Empty, Color.FromArgb(246, 212, 231));
        targetCard.Controls.Add(NewSectionTitle("选择目标和图片", "Target and icon image"), 0, 0);
        targetCard.Controls.Add(NewHintLabel(NativeLocalizationService.Text(
            "支持直接拖入 .lnk、EXE、PNG、JPG 或真实 ICO。输入框只接收对应类型，避免误识别。",
            "Drop a .lnk, EXE, PNG, JPG, or real ICO directly. Each field accepts only its matching type to avoid misidentification.")), 0, 1);

        TableLayoutPanel targetGrid = NewFieldGrid();
        targetGrid.Controls.Add(NewLabel("目标应用", "Shortcut .lnk or program EXE"), 0, 0);
        targetGrid.SetColumnSpan(targetGrid.GetControlFromPosition(0, 0), 2);
        appBox = NewTextBox();
        targetGrid.Controls.Add(NewTextBoxHost(appBox), 0, 1);
        Button browseAppButton = NewButton("浏览", 116, false);
        tips.SetToolTip(browseAppButton, NativeLocalizationService.Text("选择快捷方式或程序 EXE。", "Select a shortcut or program EXE."));
        browseAppButton.Click += delegate { BrowseAppPath(); };
        targetGrid.Controls.Add(browseAppButton, 1, 1);

        targetGrid.Controls.Add(NewLabel("图标图片", "Image or ICO"), 0, 2);
        targetGrid.SetColumnSpan(targetGrid.GetControlFromPosition(0, 2), 2);
        imageBox = NewTextBox();
        targetGrid.Controls.Add(NewTextBoxHost(imageBox), 0, 3);
        Button browseImageButton = NewButton("浏览", 116, false);
        tips.SetToolTip(browseImageButton, NativeLocalizationService.Text("选择 PNG、JPG 或真实 ICO。", "Select a PNG, JPG, or real ICO."));
        browseImageButton.Click += delegate { BrowseImagePath(); };
        targetGrid.Controls.Add(browseImageButton, 1, 3);
        targetCard.Controls.Add(targetGrid, 0, 2);
        TableLayoutPanel detectionPanel = NewDetectionSummaryPanel();
        detectionLabel = NewDetectionLine(L("自动识别", "Auto detection"), true);
        detectionTypeLabel = NewDetectionLine(L("类型：等待选择目标应用", "Type: waiting for target app"), false);
        detectionMechanismLabel = NewDetectionLine(L("机制：-", "Mechanism: -"), false);
        detectionRiskLabel = NewDetectionLine(L("风险：-", "Risk: -"), false);
        detectionRecommendedLabel = NewDetectionLine(L("推荐：-", "Recommended: -"), false);
        detectionDisabledLabel = NewDetectionLine(L("禁用：-", "Disabled: -"), false);
        detectionEvidenceLabel = NewDetectionLine(L("证据：-", "Evidence: -"), false);
        detectionPanel.Controls.Add(detectionLabel, 0, 0);
        detectionPanel.Controls.Add(detectionTypeLabel, 0, 1);
        detectionPanel.Controls.Add(detectionMechanismLabel, 0, 2);
        detectionPanel.Controls.Add(detectionRiskLabel, 0, 3);
        detectionPanel.Controls.Add(detectionRecommendedLabel, 0, 4);
        detectionPanel.Controls.Add(detectionDisabledLabel, 0, 5);
        detectionPanel.Controls.Add(detectionEvidenceLabel, 0, 6);
        ApplyOpaqueSurface(detectionPanel, ((SoftCardPanel)detectionPanel).FillColor);
        targetCard.Controls.Add(detectionPanel, 0, 3);
        ApplyOpaqueSurface(targetCard, ((SoftCardPanel)targetCard).FillColor);
        contentStack.Controls.Add(targetCard, 0, 0);

        optionsCard = NewCard();
        optionsCard.Dock = DockStyle.Fill;
        SetCardStyle(optionsCard, Color.FromArgb(255, 250, 253), Color.Empty, Color.FromArgb(248, 205, 228));
        optionsCard.Controls.Add(NewSectionTitle("选择方案", "Stable first, advanced optional"), 0, 0);
        optionsCard.Controls.Add(NewHintLabel(NativeLocalizationService.Text(
            "默认适合普通桌面快捷方式。任务栏、托盘或会重写快捷方式的应用，建议勾选 EXE 图标资源并刷新缓存。",
            "The default is for ordinary desktop shortcuts. For taskbar, tray, or self-rewriting shortcuts, select EXE icon resources and refresh the cache.")), 0, 1);

        FlowLayoutPanel quickOptions = NewFlowPanel();
        selectAllBox = NewCheckBox("一键全选");
        tips.SetToolTip(selectAllBox, "Enable all enhanced options");
        quickOptions.Controls.Add(selectAllBox);
        optionsCard.Controls.Add(quickOptions, 0, 2);
        selectAllReasonLabel = NewOptionReasonLabel("");
        optionsCard.Controls.Add(selectAllReasonLabel, 0, 3);

        optionsGrid = NewOptionsGrid();
        patchExeBox = NewCheckBox("同步 EXE 图标资源（任务栏）");
        tips.SetToolTip(patchExeBox, "Sync EXE icon resource for taskbar and Alt+Tab.");
        optionsGrid.Controls.Add(patchExeBox, 0, 0);
        exeOptionReasonLabel = NewOptionReasonLabel("");
        optionsGrid.Controls.Add(exeOptionReasonLabel, 0, 1);

        patchRuntimeBox = NewCheckBox("同步运行时资产（托盘）");
        tips.SetToolTip(patchRuntimeBox, "Sync runtime icon assets used by tray or small task panels.");
        optionsGrid.Controls.Add(patchRuntimeBox, 0, 2);
        runtimeOptionReasonLabel = NewOptionReasonLabel("");
        optionsGrid.Controls.Add(runtimeOptionReasonLabel, 0, 3);

        refreshCacheBox = NewCheckBox("刷新 Windows 图标缓存（增强必选）");
        tips.SetToolTip(refreshCacheBox, "Refresh Explorer and Shell icon cache after changing enhanced targets.");
        refreshCacheBox.Checked = true;
        optionsGrid.Controls.Add(refreshCacheBox, 0, 4);

        experimentalAssetsBox = NewCheckBox("实验覆盖：更多资产");
        tips.SetToolTip(experimentalAssetsBox, "Scan common app resource folders for icon-like assets.");
        optionsGrid.Controls.Add(experimentalAssetsBox, 0, 5);
        experimentalOptionReasonLabel = NewOptionReasonLabel("");
        optionsGrid.Controls.Add(experimentalOptionReasonLabel, 0, 6);
        optionsCard.Controls.Add(optionsGrid, 0, 4);

        TableLayoutPanel experimentalRow = NewFieldGrid();
        experimentalRow.Controls.Add(NewLabel("扫描深度", "Asset scan depth"), 0, 0);
        experimentalRow.SetColumnSpan(experimentalRow.GetControlFromPosition(0, 0), 2);
        experimentalDepthBox = new ComboBox();
        experimentalDepthBox.DropDownStyle = ComboBoxStyle.DropDownList;
        experimentalDepthBox.Items.AddRange(new object[] {
            NativeLocalizationService.Text("浅：命名白名单", "Shallow: name allowlist"),
            NativeLocalizationService.Text("中：常见资源目录", "Medium: common resource folders"),
            NativeLocalizationService.Text("深：递归扫描（高风险）", "Deep: recursive scan (high risk)")
        });
        experimentalDepthBox.SelectedIndex = 0;
        experimentalDepthBox.Enabled = false;
        experimentalDepthBox.Dock = DockStyle.Fill;
        experimentalDepthBox.Margin = new Padding(0, 2, 12, 8);
        experimentalRow.Controls.Add(experimentalDepthBox, 0, 1);
        experimentalRow.SetColumnSpan(experimentalDepthBox, 2);
        experimentalStoreBox = NewCheckBox("MSIX/UWP 高风险实验项");
        tips.SetToolTip(experimentalStoreBox, "Experimental only. Store apps may fail or revert because of package integrity and permissions.");
        if (storeMode)
        {
            experimentalStoreBox.Checked = false;
            experimentalStoreBox.Enabled = false;
            tips.SetToolTip(experimentalStoreBox, L("Microsoft Store 发行版只诊断 MSIX/UWP，不修改其他商店应用包。", "The Microsoft Store edition diagnoses MSIX/UWP targets but never modifies other Store packages."));
        }
        experimentalRow.Controls.Add(experimentalStoreBox, 0, 2);
        experimentalRow.SetColumnSpan(experimentalStoreBox, 2);
        experimentalRow.Visible = false;
        optionsCard.Controls.Add(experimentalRow, 0, 5);
        ApplyOpaqueSurface(optionsCard, ((SoftCardPanel)optionsCard).FillColor);
        contentStack.Controls.Add(optionsCard, 1, 0);

        actionCard = NewCard();
        actionCard.AutoSize = false;
        actionCard.Height = 268;
        SetCardStyle(actionCard, Color.FromArgb(255, 242, 249), Color.FromArgb(250, 246, 255), Color.FromArgb(246, 194, 222));
        actionTitle = NewSectionTitle("执行", "Apply, check and recover");
        actionTitle.Margin = new Padding(0, 0, 0, 16);
        actionCard.Controls.Add(actionTitle, 0, 0);

        TableLayoutPanel actionGroups = new TableLayoutPanel();
        actionGroups.Dock = DockStyle.Top;
        actionGroups.AutoSize = true;
        actionGroups.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        actionGroups.ColumnCount = 2;
        actionGroups.RowCount = 1;
        actionGroups.Margin = new Padding(0);
        actionGroups.Padding = new Padding(0);
        actionGroups.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));
        actionGroups.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58F));
        actionGroups.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        TableLayoutPanel commonActionGroup = NewActionGroup("常用操作", "Common actions", 3, 2, out primaryActionRow);
        commonActionGroup.Margin = new Padding(0, 0, 12, 0);
        TableLayoutPanel engineeringActionGroup = NewActionGroup("工具与验收", "Tools and validation", 3, 3, out secondaryActionRow);
        engineeringActionGroup.Margin = new Padding(12, 0, 0, 0);
        actionGroups.Controls.Add(commonActionGroup, 0, 0);
        actionGroups.Controls.Add(engineeringActionGroup, 1, 0);
        actionCard.Controls.Add(actionGroups, 0, 1);

        applyButton = NewButton("应用方案", 150, true);
        tips.SetToolTip(applyButton, "按当前勾选项执行图标方案；执行前会创建备份。需要先选择目标应用和图片。\r\nApply the selected icon plan and create a backup first. A target app and image are required.");
        applyButton.Click += delegate { InvokeApply(); };
        AddActionGridButton(primaryActionRow, applyButton, 0);
        precheckButton = NewButton("预检查", 120, false);
        tips.SetToolTip(precheckButton, "只分析目标类型、真实 EXE、候选资产、权限和风险，不修改任何文件。\r\nAnalyze the target, resolved EXE, assets, permissions and risks without changing files.");
        precheckButton.Click += delegate { InvokePrecheck(); };
        AddActionGridButton(primaryActionRow, precheckButton, 1);
        rollbackLatestButton = NewButton("回滚最近", 132, false);
        tips.SetToolTip(rollbackLatestButton, "恢复当前目标最近一次有效备份；回滚前会先保存当前状态。\r\nRestore the latest valid backup for the selected target after saving its current state.");
        rollbackLatestButton.Click += delegate { InvokeRollback(false); };
        AddActionGridButton(primaryActionRow, rollbackLatestButton, 2);
        diagnosticsButton = NewButton("导出诊断", 132, false);
        tips.SetToolTip(diagnosticsButton, "导出系统、DPI、目标识别、图片签名、资产扫描和备份摘要，不复制用户文件内容。\r\nExport system, DPI, detection, image-signature, asset-scan and backup summaries without copying file contents.");
        diagnosticsButton.Click += delegate { InvokeDiagnostics(); };
        AddActionGridButton(primaryActionRow, diagnosticsButton, 3);
        issuePackageButton = NewButton("问题包", 120, false);
        tips.SetToolTip(issuePackageButton, "把诊断信息、最近日志和失败建议打包，便于复现和反馈问题。\r\nPackage diagnostics, recent logs and failure suggestions for reproducible bug reports.");
        issuePackageButton.Click += delegate { InvokeIssuePackage(); };
        AddActionGridButton(primaryActionRow, issuePackageButton, 4);
        selfIconButton = NewButton("本工具图标", 140, false);
        tips.SetToolTip(selfIconButton, "更换 AppIconChanger 自身 EXE 和快捷方式图标；程序可能需要关闭、更新并重新启动。\r\nChange AppIconChanger's own EXE and shortcut icon; the app may close, update and restart.");
        selfIconButton.Click += delegate { InvokeSelfIcon(); };
        ConfigureSelfIconButtonForSignature();
        AddActionGridButton(primaryActionRow, selfIconButton, 5);

        openExeFolderButton = NewButton("打开 EXE 文件夹", 170, false);
        tips.SetToolTip(openExeFolderButton, "打开自动识别出的真实应用 EXE 所在目录；需要先选择目标应用。\r\nOpen the folder containing the resolved application EXE. Select a target app first.");
        openExeFolderButton.Click += delegate { OpenExeFolder(); };
        AddActionGridButton(secondaryActionRow, openExeFolderButton, 0);
        openIconFolderButton = NewButton("打开 Icons 文件夹", 170, false);
        tips.SetToolTip(openIconFolderButton, "打开长期保存快捷方式 ICO 的本地目录；删除该目录可能让已设置的快捷方式图标失效。\r\nOpen the persistent shortcut-icon folder. Deleting it may break icons already assigned to shortcuts.");
        openIconFolderButton.Click += delegate { OpenIconFolder(); };
        AddActionGridButton(secondaryActionRow, openIconFolderButton, 1);
        backupManagerButton = NewButton("备份管理", 130, false);
        tips.SetToolTip(backupManagerButton, "展开当前目标的备份列表，可筛选、预览清理或回滚指定备份。\r\nOpen the selected target's backup list to filter, preview cleanup or restore a chosen backup.");
        AddActionGridButton(secondaryActionRow, backupManagerButton, 2);
        regressionCaseButton = NewButton("问题包→回归", 150, false);
        tips.SetToolTip(regressionCaseButton, "从问题包生成脱敏回归样例，用于修复后自动复测同类故障。\r\nCreate a sanitized regression fixture from an issue package for repeatable post-fix testing.");
        regressionCaseButton.Click += delegate { InvokeRegressionCase(); };
        AddActionGridButton(secondaryActionRow, regressionCaseButton, 3);
        fieldEvidenceButton = NewButton("现场验收", 130, false);
        tips.SetToolTip(fieldEvidenceButton, "生成真实设备验收记录，包含系统、DPI、权限和测试项目模板。\r\nCreate JSON and Markdown field-evidence records for OS, DPI, permission and device testing.");
        fieldEvidenceButton.Click += delegate { InvokeFieldEvidence(); };
        AddActionGridButton(secondaryActionRow, fieldEvidenceButton, 4);
        attachFieldEvidenceButton = NewButton("附加证据", 130, false);
        tips.SetToolTip(attachFieldEvidenceButton, "把截图、诊断文件、问题包或 HTTPS 链接登记到指定验收项目。\r\nAttach a screenshot, diagnostic file, issue package or HTTPS URL to a field-evidence item.");
        attachFieldEvidenceButton.Click += delegate { InvokeAttachFieldEvidence(); };
        AddActionGridButton(secondaryActionRow, attachFieldEvidenceButton, 5);
        mergeFieldEvidenceButton = NewButton("合并证据", 130, false);
        tips.SetToolTip(mergeFieldEvidenceButton, "合并多台设备导出的现场验收 JSON，形成统一测试记录。\r\nMerge field-evidence JSON files from multiple devices into one validation record.");
        mergeFieldEvidenceButton.Click += delegate { InvokeMergeFieldEvidence(); };
        AddActionGridButton(secondaryActionRow, mergeFieldEvidenceButton, 6);
        validateFieldEvidenceButton = NewButton("校验证据", 130, false);
        tips.SetToolTip(validateFieldEvidenceButton, "检查现场证据覆盖范围、附件摘要和缺失项目，并判断是否满足发布门禁。\r\nValidate evidence coverage, attachment summaries and missing items against the release gate.");
        validateFieldEvidenceButton.Click += delegate { InvokeValidateFieldEvidence(); };
        AddActionGridButton(secondaryActionRow, validateFieldEvidenceButton, 7);
        managedAppsButton = NewButton("已管理应用", 140, false);
        tips.SetToolTip(managedAppsButton, "扫描已登记应用是否更新或重置图标，并在用户确认后重应用。不会常驻后台或静默修改。\r\nScan managed apps for updates or icon resets and reapply only after confirmation. No background watcher or silent changes.");
        managedAppsButton.Click += delegate { OpenManagedApps(); };
        AddActionGridButton(secondaryActionRow, managedAppsButton, 8);
        ApplyOpaqueSurface(actionCard, ((SoftCardPanel)actionCard).FillColor);
        rootLayout.Controls.Add(actionCard, 0, 2);

        TableLayoutPanel backupCard = NewCard();
        backupCard.Visible = false;
        SetCardStyle(backupCard, Color.FromArgb(255, 252, 255), Color.Empty, Color.FromArgb(235, 214, 242));
        backupCard.Controls.Add(NewSectionTitle("备份管理", "Select an old backup when needed"), 0, 0);
        FlowLayoutPanel backupFilterRow = NewFlowPanel();
        Label backupTypeLabel = NewHintLabel("备份类型 / Backup type");
        backupTypeLabel.Margin = new Padding(0, 7, 10, 0);
        backupFilterRow.Controls.Add(backupTypeLabel);
        backupTypeBox = new ComboBox();
        backupTypeBox.DropDownStyle = ComboBoxStyle.DropDownList;
        backupTypeBox.Width = 260;
        backupTypeBox.Height = 34;
        backupTypeBox.Margin = new Padding(0, 0, 10, 10);
        backupTypeBox.Items.AddRange(new object[] {
            "全部 / All",
            "EXE 图标资源 / EXE",
            "仅快捷方式 / Shortcut-only",
            "PWA 图标源 / PWA",
            "Squirrel / Electron",
            "MSIX/UWP",
            "包含运行时资产 / Runtime assets"
        });
        backupTypeBox.SelectedIndex = 0;
        backupTypeBox.SelectedIndexChanged += delegate
        {
            if (backupCard.Visible && backupList != null && !string.IsNullOrWhiteSpace(GetAppPathOrEmpty())) RefreshBackupList();
        };
        backupFilterRow.Controls.Add(backupTypeBox);
        backupCard.Controls.Add(backupFilterRow, 0, 1);
        FlowLayoutPanel backupActionRow = NewFlowPanel();
        refreshBackupsButton = NewButton("刷新列表", 120, false);
        refreshBackupsButton.Click += delegate { RefreshBackupList(); };
        backupActionRow.Controls.Add(refreshBackupsButton);
        rollbackSelectedButton = NewButton("回滚选中", 130, false);
        rollbackSelectedButton.Click += delegate { InvokeRollback(true); };
        backupActionRow.Controls.Add(rollbackSelectedButton);
        previewCleanupButton = NewButton("预览清理", 130, false);
        previewCleanupButton.Click += delegate { InvokeBackupCleanup(true); };
        backupActionRow.Controls.Add(previewCleanupButton);
        cleanupBackupsButton = NewButton("清理旧备份", 140, false);
        cleanupBackupsButton.Click += delegate { InvokeBackupCleanup(false); };
        backupActionRow.Controls.Add(cleanupBackupsButton);
        backupCard.Controls.Add(backupActionRow, 0, 2);
        backupList = new ListBox();
        backupList.Dock = DockStyle.Top;
        backupList.Height = 90;
        backupList.Margin = new Padding(0, 2, 0, 10);
        backupList.HorizontalScrollbar = true;
        backupCard.Controls.Add(backupList, 0, 3);
        TableLayoutPanel rollbackGrid = NewFieldGrid();
        rollbackGrid.Controls.Add(NewLabel("指定备份文件或目录", "Optional backup file or folder"), 0, 0);
        rollbackGrid.SetColumnSpan(rollbackGrid.GetControlFromPosition(0, 0), 2);
        rollbackBox = NewTextBox();
        rollbackGrid.Controls.Add(NewTextBoxHost(rollbackBox), 0, 1);
        Button browseRollbackButton = NewButton("浏览", 116, false);
        browseRollbackButton.Click += delegate { BrowseRollbackPath(); };
        rollbackGrid.Controls.Add(browseRollbackButton, 1, 1);
        backupCard.Controls.Add(rollbackGrid, 0, 4);
        ApplyOpaqueSurface(backupCard, ((SoftCardPanel)backupCard).FillColor);
        contentStack.Controls.Add(backupCard, 0, 1);
        contentStack.SetColumnSpan(backupCard, 2);

        backupManagerButton.Click += delegate
        {
            backupCard.Visible = !backupCard.Visible;
            backupManagerButton.Text = backupCard.Visible ? "隐藏备份" : "备份管理";
            if (backupCard.Visible)
            {
                RefreshBackupList();
            }
        };

        TableLayoutPanel logPanel = NewCard();
        logPanel.Dock = DockStyle.Top;
        logPanel.AutoSize = false;
        logPanel.Height = 132;
        logPanel.Margin = new Padding(0, 10, 0, 8);
        SetCardStyle(logPanel, Color.FromArgb(255, 253, 255), Color.Empty, Color.FromArgb(238, 220, 244));
        TableLayoutPanel logHeader = new TableLayoutPanel();
        logHeader.Dock = DockStyle.Top;
        logHeader.AutoSize = true;
        logHeader.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        logHeader.ColumnCount = 2;
        logHeader.Margin = new Padding(0);
        logHeader.Padding = new Padding(0);
        logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170F));
        logHeader.Controls.Add(NewSectionTitle("日志", "Log"), 0, 0);
        copyLogButton = NewButton("复制完整日志", 150, false);
        copyLogButton.Margin = new Padding(0, 0, 0, 8);
        tips.SetToolTip(copyLogButton, "Copy the full GUI log to clipboard");
        copyLogButton.Click += delegate { InvokeCopyLog(); };
        logHeader.Controls.Add(copyLogButton, 1, 0);
        logPanel.Controls.Add(logHeader, 0, 0);
        logBox = new TextBox();
        logBox.Multiline = true;
        logBox.ReadOnly = true;
        logBox.ScrollBars = ScrollBars.Vertical;
        logBox.Font = NewMonoFont(9F, FontStyle.Regular);
        logBox.BackColor = Color.FromArgb(255, 255, 255);
        logBox.BorderStyle = BorderStyle.None;
        logBox.Dock = DockStyle.Fill;
        logBox.Margin = new Padding(0, 4, 0, 0);
        logPanel.Controls.Add(logBox, 0, 1);
        ApplyOpaqueSurface(logPanel, ((SoftCardPanel)logPanel).FillColor);
        contentStack.Controls.Add(logPanel, 0, 2);
        contentStack.SetColumnSpan(logPanel, 2);

        statusLabel = new Label();
        statusLabel.Text = NativeLocalizationService.Text("就绪", "Ready");
        statusLabel.Dock = DockStyle.Fill;
        statusLabel.ForeColor = DetectionHintTextColor;
        statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        statusLabel.Padding = new Padding(4, 0, 0, 0);
        statusLabel.BackColor = BackColor;
        rootLayout.Controls.Add(statusLabel, 0, 4);

        selectAllBox.CheckedChanged += delegate
        {
            if (updatingOptionsFromDetection)
            {
                return;
            }
            if (selectAllBox.Checked)
            {
                patchExeBox.Checked = true;
                patchRuntimeBox.Checked = true;
                refreshCacheBox.Checked = true;
                experimentalAssetsBox.Checked = true;
            }
            else
            {
                patchExeBox.Checked = false;
                patchRuntimeBox.Checked = false;
                refreshCacheBox.Checked = false;
                experimentalAssetsBox.Checked = false;
            }
            UpdateRefreshRequirement();
        };
        experimentalAssetsBox.CheckedChanged += delegate
        {
            if (updatingOptionsFromDetection)
            {
                return;
            }
            experimentalRow.Visible = experimentalAssetsBox.Checked;
            experimentalDepthBox.Enabled = experimentalAssetsBox.Checked;
            if (experimentalAssetsBox.Checked)
            {
                patchRuntimeBox.Checked = true;
                patchExeBox.Checked = true;
            }
            UpdateRefreshRequirement();
        };
        patchRuntimeBox.CheckedChanged += delegate
        {
            if (updatingOptionsFromDetection)
            {
                return;
            }
            if (patchRuntimeBox.Checked)
            {
                patchExeBox.Checked = true;
            }
            UpdateRefreshRequirement();
        };
        patchExeBox.CheckedChanged += delegate
        {
            if (updatingOptionsFromDetection)
            {
                return;
            }
            if (!patchExeBox.Checked)
            {
                patchRuntimeBox.Checked = false;
            }
            UpdateRefreshRequirement();
        };
        refreshCacheBox.CheckedChanged += delegate { UpdateRefreshRequirement(); };

        EnableDrop(appBox, true);
        EnableDrop(imageBox, false);
        EnableDrop(rollbackBox, true);
        appBox.TextChanged += delegate
        {
            ResetDetectionUi(NativeLocalizationService.Text("自动识别：等待确认目标", "Auto detection: waiting to classify target"));
        };
        appBox.Leave += delegate { AutoDetectTarget(false); };
        UpdateRefreshRequirement();
        UpdateTargetActionState();
        NativeLocalizationService.LocalizeControlTree(this);
        LocalizeToolTips(this);
        Shown += delegate
        {
            ApplyInitialDpiSize();
            FitWindowToWorkingArea();
            BeginInvoke(new MethodInvoker(ScanManagedAppsOnStartup));
        };
    }

    private void SwitchInterfaceLanguage()
    {
        string before = NativeLocalizationService.CurrentLanguageCode;
        if (!NativeLocalizationService.PromptAndSaveLanguage(this, false)) return;
        if (string.Equals(before, NativeLocalizationService.CurrentLanguageCode, StringComparison.OrdinalIgnoreCase)) return;
        Application.Restart();
        Close();
    }

    private void LocalizeToolTips(Control root)
    {
        if (root == null) return;
        string tip = tips.GetToolTip(root);
        if (!string.IsNullOrWhiteSpace(tip)) tips.SetToolTip(root, NativeLocalizationService.LocalizeDisplayText(tip));
        foreach (Control child in root.Controls) LocalizeToolTips(child);
    }

    private void ToggleWindowState()
    {
        FormWindowState target = WindowState == FormWindowState.Maximized
            ? FormWindowState.Normal
            : FormWindowState.Maximized;
        SetWindowStateWithStableLayout(target);
    }

    private void SetWindowStateWithStableLayout(FormWindowState target)
    {
        if (windowStateTransitionInProgress || WindowState == target)
        {
            return;
        }

        windowStateTransitionInProgress = true;
        SuspendLayout();
        rootLayout.SuspendLayout();
        contentPanel.SuspendLayout();
        contentStack.SuspendLayout();

        try
        {
            WindowState = target;
        }
        finally
        {
            try
            {
                contentStack.ResumeLayout(true);
                contentPanel.ResumeLayout(true);
                rootLayout.ResumeLayout(true);
                ResumeLayout(true);

                PerformLayout();
                rootLayout.PerformLayout();
                contentPanel.PerformLayout();
                contentStack.PerformLayout();
            }
            finally
            {
                windowStateTransitionInProgress = false;
            }
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyNativeWindowTheme();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        SuspendLayout();
        rootLayout.SuspendLayout();
        contentPanel.SuspendLayout();
        contentStack.SuspendLayout();
        try
        {
            base.OnDpiChanged(e);
            if (WindowState == FormWindowState.Normal && !e.SuggestedRectangle.IsEmpty)
            {
                Bounds = ConstrainToWorkingArea(e.SuggestedRectangle);
            }
            FitWindowToWorkingArea();
            ApplyNativeWindowTheme();
        }
        finally
        {
            contentStack.ResumeLayout(true);
            contentPanel.ResumeLayout(true);
            rootLayout.ResumeLayout(true);
            ResumeLayout(true);
            Invalidate(true);
        }
    }

    private void FitWindowToWorkingArea()
    {
        Rectangle working = Screen.FromControl(this).WorkingArea;
        int maxWidth = Math.Max(720, (int)Math.Floor(working.Width * 0.9D));
        int maxHeight = Math.Max(500, (int)Math.Floor(working.Height * 0.9D));
        int minimumWidth = Math.Min(NativeDpiService.ScaleLogical(this, 900), maxWidth);
        int minimumHeight = Math.Min(NativeDpiService.ScaleLogical(this, 620), maxHeight);
        MinimumSize = new Size(minimumWidth, minimumHeight);
        if (WindowState == FormWindowState.Normal)
        {
            Size = new Size(Math.Min(Width, maxWidth), Math.Min(Height, maxHeight));
        }
    }

    private void ApplyInitialDpiSize()
    {
        Size = new Size(
            NativeDpiService.ScaleLogical(this, 1220),
            NativeDpiService.ScaleLogical(this, 820));
    }

    private static Rectangle ConstrainToWorkingArea(Rectangle suggested)
    {
        Rectangle working = Screen.FromRectangle(suggested).WorkingArea;
        int maxWidth = Math.Max(720, (int)Math.Floor(working.Width * 0.9D));
        int maxHeight = Math.Max(500, (int)Math.Floor(working.Height * 0.9D));
        int width = Math.Min(suggested.Width, maxWidth);
        int height = Math.Min(suggested.Height, maxHeight);
        int left = Math.Max(working.Left, Math.Min(suggested.Left, working.Right - width));
        int top = Math.Max(working.Top, Math.Min(suggested.Top, working.Bottom - height));
        return new Rectangle(left, top, width, height);
    }

    private void ApplyNativeWindowTheme()
    {
        try
        {
            int corner = DwmRoundCorners;
            DwmSetWindowAttribute(Handle, DwmWindowCornerPreference, ref corner, Marshal.SizeOf(typeof(int)));

            int border = ToColorRef(Color.FromArgb(246, 174, 214));
            DwmSetWindowAttribute(Handle, DwmBorderColor, ref border, Marshal.SizeOf(typeof(int)));

            int caption = ToColorRef(Color.FromArgb(255, 239, 247));
            DwmSetWindowAttribute(Handle, DwmCaptionColor, ref caption, Marshal.SizeOf(typeof(int)));

            int text = ToColorRef(Color.FromArgb(78, 48, 86));
            DwmSetWindowAttribute(Handle, DwmTextColor, ref text, Marshal.SizeOf(typeof(int)));
        }
        catch
        {
        }
    }

    private static int ToColorRef(Color color)
    {
        return color.R | (color.G << 8) | (color.B << 16);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmNcHitTest && WindowState == FormWindowState.Normal)
        {
            Point point = PointToClient(new Point(GetSignedLowWord(m.LParam), GetSignedHighWord(m.LParam)));
            int hit = GetResizeHitTest(point, ClientSize, NativeDpiService.ScaleLogical(this, 8));
            if (hit != 0)
            {
                m.Result = (IntPtr)hit;
                return;
            }
        }

        base.WndProc(ref m);
    }

    private static int GetResizeHitTest(Point point, Size clientSize, int resizeGripSize)
    {
        int grip = Math.Max(1, resizeGripSize);
        bool left = point.X <= grip;
        bool right = point.X >= clientSize.Width - grip;
        bool top = point.Y <= grip;
        bool bottom = point.Y >= clientSize.Height - grip;

        if (top && left) return HtTopLeft;
        if (top && right) return HtTopRight;
        if (bottom && left) return HtBottomLeft;
        if (bottom && right) return HtBottomRight;
        if (left) return HtLeft;
        if (right) return HtRight;
        if (top) return HtTop;
        if (bottom) return HtBottom;
        return 0;
    }

    private static int GetSignedLowWord(IntPtr value)
    {
        return unchecked((short)((long)value & 0xFFFF));
    }

    private static int GetSignedHighWord(IntPtr value)
    {
        return unchecked((short)(((long)value >> 16) & 0xFFFF));
    }

    private void AttachWindowDrag(Control control)
    {
        control.MouseDown += delegate(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ReleaseCapture();
                SendMessage(Handle, WmNcLeftButtonDown, (IntPtr)HtCaption, IntPtr.Zero);
            }
        };
    }

    public void AssertSelfTest()
    {
        if (appBox == null || imageBox == null || logBox == null || statusLabel == null ||
            detectionLabel == null || detectionTypeLabel == null || detectionRiskLabel == null ||
            detectionMechanismLabel == null || detectionRecommendedLabel == null || detectionDisabledLabel == null || detectionEvidenceLabel == null ||
            selectAllReasonLabel == null || exeOptionReasonLabel == null || runtimeOptionReasonLabel == null || experimentalOptionReasonLabel == null)
        {
            throw new InvalidOperationException("Native GUI self-test failed: missing required controls.");
        }
        if (precheckButton == null || applyButton == null || diagnosticsButton == null || issuePackageButton == null || regressionCaseButton == null || fieldEvidenceButton == null || attachFieldEvidenceButton == null || mergeFieldEvidenceButton == null || validateFieldEvidenceButton == null || selfIconButton == null ||
            backupTypeBox == null || refreshBackupsButton == null || rollbackSelectedButton == null || previewCleanupButton == null || cleanupBackupsButton == null ||
            copyLogButton == null || openExeFolderButton == null || openIconFolderButton == null || backupManagerButton == null || managedAppsButton == null || languageButton == null ||
            minimizeButton == null || maximizeButton == null || closeButton == null)
        {
            throw new InvalidOperationException("Native GUI self-test failed: missing required buttons.");
        }
        if (Icon == null)
        {
            throw new InvalidOperationException("Native GUI self-test failed: missing product icon.");
        }

        AssertDetectionUiBehavior();
        AssertLocalizationContract();
        AssertLogCopyBehavior();
        AssertFailureDialogBehavior();
        AssertChromeButtonRenderingContract();
        AssertActionAreaContract();
        AssertWindowResizeContract();
        AssertWindowStateRenderingBehavior();
        AssertFontClarityContract();
        AssertLayoutHealth();
    }

    private void AssertLocalizationContract()
    {
        Control[] controls = new Control[]
        {
            this, actionTitle, applyButton, precheckButton, rollbackLatestButton,
            diagnosticsButton, issuePackageButton, selfIconButton, openExeFolderButton,
            openIconFolderButton, backupManagerButton, fieldEvidenceButton,
            attachFieldEvidenceButton, mergeFieldEvidenceButton, validateFieldEvidenceButton,
            detectionLabel, selectAllBox, patchExeBox, patchRuntimeBox,
            refreshCacheBox, experimentalAssetsBox
        };
        foreach (Control control in controls)
        {
            if (control != null && HasBilingualUiDelimiter(control.Text))
            {
                throw new InvalidOperationException("Native GUI localization self-test failed: bilingual text remains in " + DescribeControl(control) + ".");
            }
        }

        Button[] tooltipButtons = new Button[]
        {
            applyButton, precheckButton, rollbackLatestButton, diagnosticsButton,
            issuePackageButton, selfIconButton, backupManagerButton, managedAppsButton
        };
        foreach (Button button in tooltipButtons)
        {
            string detail = tips.GetToolTip(button);
            if (HasBilingualUiDelimiter(detail))
            {
                throw new InvalidOperationException("Native GUI localization self-test failed: bilingual tooltip remains for " + button.Name + ".");
            }
        }
    }

    private static bool HasBilingualUiDelimiter(string value)
    {
        return !string.IsNullOrWhiteSpace(value) &&
            (value.IndexOf("  /  ", StringComparison.Ordinal) >= 0 ||
             value.IndexOf(" / ", StringComparison.Ordinal) >= 0);
    }

    private void AssertChromeButtonRenderingContract()
    {
        if (minimizeButton.Glyph != ChromeGlyph.Minimize ||
            maximizeButton.Glyph != ChromeGlyph.Heart ||
            closeButton.Glyph != ChromeGlyph.Close)
        {
            throw new InvalidOperationException("Native GUI chrome self-test failed: the title-bar glyph mapping is incorrect.");
        }

        foreach (ChromeButton button in new ChromeButton[] { minimizeButton, maximizeButton, closeButton })
        {
            RectangleF bounds = button.GetGlyphBoundsForSelfTest();
            float glyphCenterX = bounds.Left + bounds.Width / 2F;
            float glyphCenterY = bounds.Top + bounds.Height / 2F;
            if (Math.Abs(glyphCenterX - button.ClientSize.Width / 2F) > 0.25F ||
                Math.Abs(glyphCenterY - button.ClientSize.Height / 2F) > 0.25F ||
                bounds.Left < 0F || bounds.Top < 0F || bounds.Right > button.ClientSize.Width || bounds.Bottom > button.ClientSize.Height)
            {
                throw new InvalidOperationException("Native GUI chrome self-test failed: a title-bar glyph is not centered inside its button.");
            }

            TableLayoutPanelCellPosition position = chromeButtonPanel.GetPositionFromControl(button);
            if (button.Anchor != AnchorStyles.None || button.Margin.Top != button.Margin.Bottom || position.Row != 0)
            {
                throw new InvalidOperationException("Native GUI chrome self-test failed: a title-bar button is not vertically centered by layout.");
            }
        }

        if (rootLayout.Padding.Top != 0 ||
            windowTitleBar.Padding.Top != windowTitleBar.Padding.Bottom ||
            chromeButtonPanel.RowCount != 1 || chromeButtonPanel.ColumnCount != 3)
        {
            throw new InvalidOperationException("Native GUI chrome self-test failed: the title-bar container uses asymmetric vertical layout.");
        }

    }

    private void AssertActionAreaContract()
    {
        if (actionTitle.Margin.Bottom < 14 ||
            primaryActionRow.ColumnCount != 3 || primaryActionRow.RowCount != 2 ||
            secondaryActionRow.ColumnCount != 3 || secondaryActionRow.RowCount != 3)
        {
            throw new InvalidOperationException("Native GUI action-area self-test failed: title spacing or categorized button grids are incomplete.");
        }

        Button[] documentedButtons = new Button[] {
            applyButton, precheckButton, rollbackLatestButton, diagnosticsButton, issuePackageButton, selfIconButton,
            openExeFolderButton, openIconFolderButton, backupManagerButton, regressionCaseButton,
            fieldEvidenceButton, attachFieldEvidenceButton, mergeFieldEvidenceButton, validateFieldEvidenceButton, managedAppsButton
        };
        foreach (Button button in documentedButtons)
        {
            string detail = tips.GetToolTip(button);
            if (button.Dock != DockStyle.Fill || string.IsNullOrWhiteSpace(detail) || detail.Length < 24)
            {
                throw new InvalidOperationException("Native GUI action-area self-test failed: aligned grid layout or localized tooltip is missing for " + button.Text + ".");
            }
        }
    }

    private void AssertWindowResizeContract()
    {
        if ((CreateParams.Style & WsThickFrame) == 0)
        {
            throw new InvalidOperationException("Native GUI resize self-test failed: WS_THICKFRAME is missing.");
        }

        Size testSize = new Size(1000, 700);
        int grip = 8;
        if (GetResizeHitTest(new Point(0, 0), testSize, grip) != HtTopLeft ||
            GetResizeHitTest(new Point(testSize.Width - 1, 0), testSize, grip) != HtTopRight ||
            GetResizeHitTest(new Point(0, testSize.Height - 1), testSize, grip) != HtBottomLeft ||
            GetResizeHitTest(new Point(testSize.Width - 1, testSize.Height - 1), testSize, grip) != HtBottomRight ||
            GetResizeHitTest(new Point(0, testSize.Height / 2), testSize, grip) != HtLeft ||
            GetResizeHitTest(new Point(testSize.Width - 1, testSize.Height / 2), testSize, grip) != HtRight ||
            GetResizeHitTest(new Point(testSize.Width / 2, 0), testSize, grip) != HtTop ||
            GetResizeHitTest(new Point(testSize.Width / 2, testSize.Height - 1), testSize, grip) != HtBottom ||
            GetResizeHitTest(new Point(testSize.Width / 2, testSize.Height / 2), testSize, grip) != 0)
        {
            throw new InvalidOperationException("Native GUI resize self-test failed: an edge or corner hit-test mapping is incorrect.");
        }

        if (FormBorderStyle != FormBorderStyle.None || Controls.Count != 1 || !object.ReferenceEquals(Controls[0], rootLayout))
        {
            throw new InvalidOperationException("Native GUI resize self-test failed: native hit testing must not use child resize overlays.");
        }
    }

    private void AssertFontClarityContract()
    {
        using (Font titleFont = NewTitleFont(24F, FontStyle.Regular))
        using (Font sectionFont = NewSectionFont(10.75F, FontStyle.Bold))
        using (Font controlFont = NewControlFont(9.5F, FontStyle.Regular))
        using (Font bodyFont = NewBodyFont(9.5F, FontStyle.Regular))
        using (Font hintFont = NewHintFont(9.25F, FontStyle.Regular))
        {
            if (softFontFamily != null && !IsSoftUiFont(titleFont))
            {
                throw new InvalidOperationException("Native GUI font clarity self-test failed: the decorative font is not reserved for the large product title.");
            }
            if (IsSoftUiFont(sectionFont) || IsSoftUiFont(controlFont) || IsSoftUiFont(bodyFont) || IsSoftUiFont(hintFont))
            {
                throw new InvalidOperationException("Native GUI font clarity self-test failed: a small UI font uses the decorative product font.");
            }
            if (UsesLightFont(sectionFont) || UsesLightFont(controlFont) || UsesLightFont(bodyFont) || UsesLightFont(hintFont))
            {
                throw new InvalidOperationException("Native GUI font clarity self-test failed: a small UI role uses a Light font family.");
            }
            if (!sectionFont.Bold)
            {
                throw new InvalidOperationException("Native GUI font clarity self-test failed: section headings are not using a distinct readable weight.");
            }
        }

        if (ContrastRatio(HintTextColor, Color.FromArgb(255, 253, 255)) < 6.5D ||
            ContrastRatio(DetectionHintTextColor, Color.FromArgb(255, 249, 253)) < 6.5D ||
            ContrastRatio(OptionReasonTextColor, Color.FromArgb(255, 253, 255)) < 6.5D)
        {
            throw new InvalidOperationException("Native GUI font clarity self-test failed: helper text contrast is below the clarity target.");
        }

        List<string> problems = new List<string>();
        AuditSmallControlFonts(this, problems);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException("Native GUI font clarity self-test failed: " + string.Join("; ", problems.ToArray()));
        }
    }

    private static void AuditSmallControlFonts(Control control, List<string> problems)
    {
        if (control.Font != null && !string.IsNullOrWhiteSpace(control.Text))
        {
            if (control.Font.SizeInPoints < 18F && IsSoftUiFont(control.Font))
            {
                problems.Add(DescribeControl(control) + " uses the decorative font below 18pt");
            }
            if (control.Font.SizeInPoints < 18F && UsesLightFont(control.Font))
            {
                problems.Add(DescribeControl(control) + " uses a Light font below 18pt");
            }
            if (control.Font.SizeInPoints < 8.74F)
            {
                problems.Add(DescribeControl(control) + " is smaller than the 8.75pt readability floor");
            }
        }

        foreach (Control child in control.Controls)
        {
            AuditSmallControlFonts(child, problems);
        }
    }

    private static bool IsSoftUiFont(Font font)
    {
        if (font == null || font.FontFamily == null)
        {
            return false;
        }
        if (softFontFamily != null && string.Equals(font.FontFamily.Name, softFontFamily.Name, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        string name = font.FontFamily.Name ?? string.Empty;
        return name.IndexOf("MaoKen", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("猫啃", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool UsesLightFont(Font font)
    {
        return font != null && font.FontFamily != null &&
            font.FontFamily.Name.IndexOf("Light", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static double ContrastRatio(Color foreground, Color background)
    {
        double foregroundLuminance = RelativeLuminance(foreground);
        double backgroundLuminance = RelativeLuminance(background);
        return (Math.Max(foregroundLuminance, backgroundLuminance) + 0.05D) /
            (Math.Min(foregroundLuminance, backgroundLuminance) + 0.05D);
    }

    private static double RelativeLuminance(Color color)
    {
        double red = LinearColorComponent(color.R / 255D);
        double green = LinearColorComponent(color.G / 255D);
        double blue = LinearColorComponent(color.B / 255D);
        return 0.2126D * red + 0.7152D * green + 0.0722D * blue;
    }

    private static double LinearColorComponent(double value)
    {
        return value <= 0.03928D ? value / 12.92D : Math.Pow((value + 0.055D) / 1.055D, 2.4D);
    }

    private void AssertWindowStateRenderingBehavior()
    {
        if (rootLayout == null || contentPanel == null || contentStack == null ||
            rootLayout.BackColor.A != 255 || contentPanel.BackColor.A != 255 || contentStack.BackColor.A != 255)
        {
            throw new InvalidOperationException("Native GUI self-test failed: stable opaque window-state layout is not configured.");
        }

        Rectangle originalBounds = Bounds;
        FormWindowState originalState = WindowState;
        try
        {
            SetWindowStateWithStableLayout(FormWindowState.Maximized);
            if (WindowState != FormWindowState.Maximized || windowStateTransitionInProgress)
            {
                throw new InvalidOperationException("Native GUI self-test failed: maximize rendering transition did not complete cleanly.");
            }
            AssertLayoutHealthForForm(this, "maximized transition");

            SetWindowStateWithStableLayout(FormWindowState.Normal);
            if (WindowState != FormWindowState.Normal || windowStateTransitionInProgress)
            {
                throw new InvalidOperationException("Native GUI self-test failed: restore rendering transition did not complete cleanly.");
            }
            AssertLayoutHealthForForm(this, "restored transition");
        }
        finally
        {
            if (WindowState != originalState)
            {
                WindowState = originalState;
            }
            if (originalState == FormWindowState.Normal)
            {
                Bounds = originalBounds;
            }
            windowStateTransitionInProgress = false;
        }
    }

    private void AssertDetectionUiBehavior()
    {
        ResetDetectionUi("自动识别：等待选择目标应用 / Auto detection: waiting for target app");
        if (applyButton.Enabled || precheckButton.Enabled || rollbackLatestButton.Enabled || openExeFolderButton.Enabled ||
            BuildUnsupportedEnhancedMessage().IndexOf("MSIX/UWP", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            throw new InvalidOperationException("Native GUI self-test failed: empty target actions or unsupported-target message are invalid.");
        }
        bool resetReasonsValid = storeMode
            ? !string.IsNullOrWhiteSpace(exeOptionReasonLabel.Text) && !string.IsNullOrWhiteSpace(runtimeOptionReasonLabel.Text)
            : string.IsNullOrWhiteSpace(exeOptionReasonLabel.Text) && string.IsNullOrWhiteSpace(runtimeOptionReasonLabel.Text);
        if (!detectionTypeLabel.Text.Contains(L("等待选择目标应用", "waiting for target app")) || !resetReasonsValid)
        {
            throw new InvalidOperationException("Native GUI self-test failed: detection reset state is invalid.");
        }

        DetectionInfo launcherInfo = new DetectionInfo();
        launcherInfo.AppKind = "wsl-ollama";
        launcherInfo.ExecutionKind = "shortcut";
        launcherInfo.Confidence = "high";
        launcherInfo.RiskLevel = "safe";
        launcherInfo.RecommendedActions = "shortcut-icon,refresh-cache";
        launcherInfo.DisabledActions = "host-exe-resource,system-exe-write,runtime-assets";
        DetectionInfo mechanismInfo = NativeAppDetectionService.CreateMechanismProfile("wsl-ollama", "safe");
        launcherInfo.MechanismRule = mechanismInfo.MechanismRule;
        launcherInfo.MechanismStableStrategy = mechanismInfo.MechanismStableStrategy;
        launcherInfo.MechanismDisabledReason = mechanismInfo.MechanismDisabledReason;
        launcherInfo.MechanismRollback = mechanismInfo.MechanismRollback;
        launcherInfo.MechanismUpdateRisk = mechanismInfo.MechanismUpdateRisk;
        launcherInfo.ResolvedExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "wsl.exe");
        launcherInfo.Reason = "shortcut target";
        launcherInfo.BackupRoot = Path.Combine(Path.GetTempPath(), "AppIconChanger-SelfTest-Backups");

        ApplyDetectionInfo(launcherInfo);

        if (patchExeBox.Enabled || patchRuntimeBox.Enabled || experimentalAssetsBox.Enabled || selectAllBox.Enabled)
        {
            throw new InvalidOperationException("Native GUI self-test failed: disabled detection options did not take effect.");
        }
        if (!detectionRecommendedLabel.Text.Contains(L("只改快捷方式", "Shortcut icon only")) || !detectionDisabledLabel.Text.Contains(L("系统 EXE 禁止写入", "System EXEs are write-protected")))
        {
            throw new InvalidOperationException("Native GUI self-test failed: detection summary did not include recommendation and disabled reason.");
        }
        if (!detectionMechanismLabel.Text.Contains("shortcut-icon") || !detectionMechanismLabel.Text.Contains("system-launcher"))
        {
            throw new InvalidOperationException("Native GUI self-test failed: mechanism summary did not include the stable shortcut-only rule.");
        }
        bool launcherExeReasonValid = storeMode
            ? exeOptionReasonLabel.Text.Contains(L("不修改任何 EXE", "never patches any EXE"))
            : exeOptionReasonLabel.Text.Contains(L("宿主 EXE", "Shared host EXEs"));
        if (!launcherExeReasonValid ||
            string.IsNullOrWhiteSpace(runtimeOptionReasonLabel.Text) ||
            string.IsNullOrWhiteSpace(experimentalOptionReasonLabel.Text) ||
            string.IsNullOrWhiteSpace(selectAllReasonLabel.Text))
        {
            throw new InvalidOperationException("Native GUI self-test failed: option-level disabled reasons are missing.");
        }

        DetectionInfo pwaInfo = NativeAppDetectionService.CreateMechanismProfile("chrome-pwa", "normal");
        pwaInfo.AppKind = "chrome-pwa";
        pwaInfo.ExecutionKind = "chrome-pwa";
        pwaInfo.Confidence = "high";
        pwaInfo.RiskLevel = "normal";
        pwaInfo.RecommendedActions = "pwa-icon-source,shortcut-icon,refresh-cache";
        pwaInfo.DisabledActions = "host-exe-resource,runtime-assets,generic-named-assets,msix-visual-assets";
        pwaInfo.ResolvedExe = Path.Combine(Path.GetTempPath(), "chrome_proxy.exe");
        pwaInfo.Reason = "browser proxy shortcut with --app-id and _crx_ icon source";
        pwaInfo.BackupRoot = Path.Combine(Path.GetTempPath(), "AppIconChanger-Pwa-SelfTest-Backups");
        ApplyDetectionInfo(pwaInfo);
        if (patchExeBox.Enabled || patchRuntimeBox.Enabled || !patchRuntimeBox.Checked ||
            experimentalAssetsBox.Enabled || experimentalStoreBox.Enabled || selectAllBox.Enabled ||
            UseAdvanced() || !refreshCacheBox.Checked || refreshCacheBox.Enabled ||
            patchRuntimeBox.Text.IndexOf(L("PWA 图标源", "PWA icon source"), StringComparison.OrdinalIgnoreCase) < 0 ||
            runtimeOptionReasonLabel.Text.IndexOf(L("浏览器宿主保持不变", "browser host remains unchanged"), StringComparison.OrdinalIgnoreCase) < 0)
        {
            throw new InvalidOperationException("Native GUI self-test failed: the dedicated PWA apply route or option presentation is incomplete.");
        }

        DetectionInfo brokenInfo = NativeAppDetectionService.CreateMechanismProfile("broken-lnk", "blocked");
        brokenInfo.AppKind = "broken-lnk";
        brokenInfo.ExecutionKind = "broken-lnk";
        brokenInfo.Confidence = "high";
        brokenInfo.RiskLevel = "blocked";
        brokenInfo.RecommendedActions = "repair-shortcut-target";
        brokenInfo.DisabledActions = "target-repair-required,exe-resource,runtime-assets";
        brokenInfo.ResolvedExe = Path.Combine(Path.GetTempPath(), "MissingApp.exe");
        brokenInfo.Reason = "shortcut target does not exist";
        ApplyDetectionInfo(brokenInfo);
        if (patchExeBox.Enabled || patchRuntimeBox.Enabled || experimentalAssetsBox.Enabled || selectAllBox.Enabled ||
            !selectAllReasonLabel.Text.Contains(L("目标 EXE 不存在", "target EXE is missing")) ||
            !exeOptionReasonLabel.Text.Contains(L("快捷方式目标不存在", "shortcut target is missing")) ||
            NativeLocalizationService.LocalizeDisplayText(BuildUnsupportedEnhancedMessage()).IndexOf(L("目标 EXE 不存在", "target EXE is missing"), StringComparison.OrdinalIgnoreCase) < 0)
        {
            throw new InvalidOperationException("Native GUI self-test failed: broken shortcut guidance or option blocking is incomplete.");
        }

        ResetDetectionUi("自动识别：等待选择目标应用 / Auto detection: waiting for target app");
    }

    private void AssertLogCopyBehavior()
    {
        string previous = logBox.Text;
        try
        {
            logBox.Clear();
            AppendLog("[INFO] Native GUI log copy self-test.");
            string text = BuildFullLogText();
            if (!text.Contains("Native GUI log copy self-test"))
            {
                throw new InvalidOperationException("Native GUI self-test failed: full log text was not generated.");
            }
        }
        finally
        {
            logBox.Text = previous;
            logBox.SelectionStart = logBox.TextLength;
            logBox.ScrollToCaret();
        }
    }

    private void AssertFailureDialogBehavior()
    {
        DetectionInfo launcherInfo = new DetectionInfo();
        launcherInfo.AppKind = "wsl-ollama";
        launcherInfo.ExecutionKind = "shortcut";
        launcherInfo.Confidence = "high";
        launcherInfo.RiskLevel = "safe";
        launcherInfo.RecommendedActions = "shortcut-icon,refresh-cache";
        launcherInfo.DisabledActions = "host-exe-resource,system-exe-write,runtime-assets";
        launcherInfo.ResolvedExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "wsl.exe");
        launcherInfo.Reason = "shortcut target";
        launcherInfo.BackupRoot = Path.Combine(Path.GetTempPath(), "AppIconChanger-SelfTest-Backups");

        ApplyDetectionInfo(launcherInfo);
        appBox.Text = launcherInfo.ResolvedExe;
        imageBox.Text = Path.Combine(Path.GetTempPath(), "missing-icon.png");

        string message = BuildFailureDialogText("正在回滚最近备份... / Restoring latest backup...", new UnauthorizedAccessException("Access to the path '" + launcherInfo.ResolvedExe + "' is denied."));
        bool permissionGuidanceValid = storeMode
            ? message.Contains(L("不会申请 UAC", "does not request UAC"))
            : message.Contains(L("原生 UAC", "native UAC"));
        if (!message.Contains(L("失败对象", "Target")) ||
            !message.Contains(L("是否管理员", "Administrator")) ||
            !message.Contains(L("失败分类", "Failure IDs")) ||
            !message.Contains("protected-host") ||
            !message.Contains("permission-required") ||
            !message.Contains(L("建议下一步", "Suggested next steps")) ||
            !permissionGuidanceValid)
        {
            throw new InvalidOperationException("Native GUI self-test failed: structured failure dialog text is incomplete.");
        }

        string fatalMessage = Program.BuildFatalStartupErrorText(new InvalidOperationException("Synthetic startup failure."));
        if (!fatalMessage.Contains(L("启动失败", "Startup failed")) ||
            !fatalMessage.Contains(L("失败对象", "Target")) ||
            !fatalMessage.Contains(L("是否管理员", "Administrator")) ||
            !fatalMessage.Contains(L("失败原因", "Reason")) ||
            !fatalMessage.Contains(L("建议下一步", "Suggested next steps")) ||
            fatalMessage.Contains(" at "))
        {
            throw new InvalidOperationException("Native GUI self-test failed: fatal startup dialog text is incomplete or exposes a stack trace.");
        }

        appBox.Clear();
        imageBox.Clear();
        ResetDetectionUi("自动识别：等待选择目标应用 / Auto detection: waiting for target app");
    }

    private void AssertLayoutHealth()
    {
        AssertLayoutHealthForForm(this, "100%");
        float[] scales = new float[] { 1.25F, 1.5F, 2F };
        foreach (float scale in scales)
        {
            using (NativeMainForm scaledForm = new NativeMainForm(runtime))
            {
                scaledForm.ShowInTaskbar = false;
                scaledForm.StartPosition = FormStartPosition.Manual;
                scaledForm.Location = new Point(-32000, -32000);
                scaledForm.Size = new Size(1220, 820);
                scaledForm.Scale(new SizeF(scale, scale));
                AssertLayoutHealthForForm(scaledForm, ((int)Math.Round(scale * 100F)).ToString() + "%");
            }
        }
    }

    private static void AssertLayoutHealthForForm(NativeMainForm form, string scaleName)
    {
        PrepareControlLayout(form);
        List<string> problems = new List<string>();
        AuditControlLayout(form, scaleName, problems);
        if (problems.Count > 0)
        {
            int take = Math.Min(problems.Count, 8);
            string[] shown = new string[take];
            for (int i = 0; i < take; i++)
            {
                shown[i] = problems[i];
            }
            throw new InvalidOperationException("Native GUI layout self-test failed at " + scaleName + ": " + string.Join("; ", shown));
        }
    }

    private static void PrepareControlLayout(Control control)
    {
        control.CreateControl();
        control.PerformLayout();
        foreach (Control child in control.Controls)
        {
            PrepareControlLayout(child);
        }
    }

    private static void AuditControlLayout(Control control, string scaleName, List<string> problems)
    {
        foreach (Control child in control.Controls)
        {
            if (!child.Visible)
            {
                continue;
            }

            if (child.Width <= 0 || child.Height <= 0)
            {
                problems.Add(DescribeControl(child) + " has non-positive size at " + scaleName);
            }

            SoftInputPanel inputPanel = child as SoftInputPanel;
            if (inputPanel != null)
            {
                TextBox textBox = null;
                foreach (Control inputChild in inputPanel.Controls)
                {
                    textBox = inputChild as TextBox;
                    if (textBox != null)
                    {
                        break;
                    }
                }
                if (textBox != null)
                {
                    int preferred = TextRenderer.MeasureText("路径 Path", textBox.Font).Height + inputPanel.Padding.Top + inputPanel.Padding.Bottom + 4;
                    if (inputPanel.Height < preferred)
                    {
                        problems.Add(DescribeControl(inputPanel) + " is shorter than text preferred height at " + scaleName);
                    }
                }
            }

            Button button = child as Button;
            if (button != null)
            {
                Size measured = TextRenderer.MeasureText(button.Text, button.Font);
                if (button.Height < measured.Height + 12 || button.Width < measured.Width + 18)
                {
                    problems.Add(DescribeControl(button) + " may clip text at " + scaleName);
                }
            }

            Label label = child as Label;
            if (label != null && label.AutoSize)
            {
                int maxWidth = label.MaximumSize.Width > 0 ? label.MaximumSize.Width : Math.Max(label.Width, 1);
                Size measured = TextRenderer.MeasureText(label.Text, label.Font, new Size(maxWidth, 0), TextFormatFlags.WordBreak);
                if (label.Height + 4 < measured.Height)
                {
                    problems.Add(DescribeControl(label) + " may clip label text at " + scaleName);
                }
            }

            Control parent = child.Parent;
            if (parent != null && parent.ClientSize.Width > 0)
            {
                bool parentScrolls = parent is ScrollableControl && ((ScrollableControl)parent).AutoScroll;
                int horizontalTolerance = parentScrolls ? 36 : 12;
                if (child.Left < -12 || child.Right > parent.ClientSize.Width + horizontalTolerance)
                {
                    problems.Add(DescribeControl(child) + " overflows horizontally at " + scaleName);
                }
                if (!parentScrolls && parent.ClientSize.Height > 0 && (child.Top < -12 || child.Bottom > parent.ClientSize.Height + 12))
                {
                    problems.Add(DescribeControl(child) + " overflows vertically at " + scaleName);
                }
            }

            AuditControlLayout(child, scaleName, problems);
        }
    }

    private static string DescribeControl(Control control)
    {
        string text = control.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            text = control.Name;
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            text = control.GetType().Name;
        }
        text = text.Replace("\r", " ").Replace("\n", " ").Trim();
        if (text.Length > 40)
        {
            text = text.Substring(0, 40) + "...";
        }
        return control.GetType().Name + " [" + text + "]";
    }

    private static TableLayoutPanel NewHeaderCard()
    {
        SoftCardPanel header = new SoftCardPanel();
        header.Dock = DockStyle.Top;
        header.AutoSize = true;
        header.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        header.ColumnCount = 3;
        header.RowCount = 2;
        header.Padding = new Padding(18, 16, 18, 16);
        header.Margin = new Padding(0, 0, 0, 14);
        header.FillColor = Color.FromArgb(255, 238, 247);
        header.FillColor2 = Color.Empty;
        header.BackColor = header.FillColor;
        header.BorderColor = Color.FromArgb(248, 190, 221);
        header.ShadowColor = Color.FromArgb(32, 218, 151, 187);
        header.Radius = 24;
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 54F));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112F));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        return header;
    }

    private static TableLayoutPanel NewWindowTitleBar()
    {
        TableLayoutPanel titleBar = new TableLayoutPanel();
        titleBar.Dock = DockStyle.Fill;
        titleBar.ColumnCount = 3;
        titleBar.RowCount = 1;
        titleBar.Padding = new Padding(4, 0, 0, 0);
        titleBar.Margin = new Padding(0, 0, 0, 4);
        titleBar.BackColor = Color.Transparent;
        titleBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34F));
        titleBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        titleBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132F));
        titleBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        return titleBar;
    }

    private static TableLayoutPanel NewChromeButtonPanel()
    {
        TableLayoutPanel panel = new TableLayoutPanel();
        panel.Dock = DockStyle.Fill;
        panel.ColumnCount = 3;
        panel.RowCount = 1;
        panel.GrowStyle = TableLayoutPanelGrowStyle.FixedSize;
        panel.Margin = new Padding(0);
        panel.Padding = new Padding(0);
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.333F));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.333F));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.334F));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        return panel;
    }

    private static ChromeButton NewChromeButton(ChromeGlyph glyph)
    {
        ChromeButton button = new ChromeButton(glyph);
        button.Width = 36;
        button.Height = 28;
        button.Anchor = AnchorStyles.None;
        button.Margin = new Padding(0);
        return button;
    }

    private static Font NewTitleFont(float size, FontStyle style)
    {
        Font soft = NewSoftFont(size, style);
        if (soft != null)
        {
            return soft;
        }
        return NewPreferredFont(new string[] { "Noto Sans SC Medium", "Yu Gothic UI Semibold", "Microsoft YaHei UI" }, size, style);
    }

    private static Font NewSectionFont(float size, FontStyle style)
    {
        return NewPreferredFont(new string[] { "Microsoft YaHei UI", "Noto Sans SC Medium", "Yu Gothic UI Semibold", "Segoe UI Variable Text", "Segoe UI" }, size, style);
    }

    private static Font NewControlFont(float size, FontStyle style)
    {
        return NewPreferredFont(new string[] { "Microsoft YaHei UI", "Noto Sans SC Medium", "Segoe UI Variable Text", "Segoe UI" }, size, style);
    }

    private static Font NewBodyFont(float size, FontStyle style)
    {
        return NewPreferredFont(new string[] { "Microsoft YaHei UI", "Noto Sans SC", "Segoe UI Variable Text", "Segoe UI" }, size, style);
    }

    private static Font NewHintFont(float size, FontStyle style)
    {
        return NewPreferredFont(new string[] { "Microsoft YaHei UI", "Noto Sans SC", "Segoe UI Variable Text", "Segoe UI" }, size, style);
    }

    private static Font NewMonoFont(float size, FontStyle style)
    {
        return NewPreferredFont(new string[] { "Cascadia Mono", "Consolas", "Courier New" }, size, style);
    }

    private static void LoadSoftFont(RuntimeContext runtime)
    {
        if (softFontLoadAttempted)
        {
            return;
        }

        softFontLoadAttempted = true;
        try
        {
            string path = runtime.ResolveUiFontPath();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return;
            }

            softFontCollection = new PrivateFontCollection();
            softFontCollection.AddFontFile(path);
            if (softFontCollection.Families != null && softFontCollection.Families.Length > 0)
            {
                softFontFamily = softFontCollection.Families[0];
            }
        }
        catch
        {
            softFontFamily = null;
        }
    }

    private static Font NewSoftFont(float size, FontStyle style)
    {
        if (softFontFamily == null)
        {
            return null;
        }

        try
        {
            FontStyle actualStyle = softFontFamily.IsStyleAvailable(style) ? style : FontStyle.Regular;
            return new Font(softFontFamily, size, actualStyle);
        }
        catch
        {
            return null;
        }
    }

    private static Font NewPreferredFont(string[] names, float size, FontStyle style)
    {
        foreach (string name in names)
        {
            try
            {
                Font font = new Font(name, size, style);
                if (font.FontFamily != null && string.Equals(font.FontFamily.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return font;
                }
                font.Dispose();
            }
            catch
            {
            }
        }

        return new Font(FontFamily.GenericSansSerif, size, style);
    }

    private static void SetCardStyle(TableLayoutPanel panel, Color fill, Color fill2, Color border)
    {
        SoftCardPanel soft = panel as SoftCardPanel;
        if (soft == null)
        {
            return;
        }

        soft.FillColor = fill;
        soft.FillColor2 = Color.Empty;
        soft.BorderColor = border;
        soft.BackColor = fill;
    }

    private static void ApplyOpaqueSurface(Control parent, Color color)
    {
        parent.BackColor = color;
        foreach (Control child in parent.Controls)
        {
            if (child is SoftCardPanel)
            {
                continue;
            }

            ApplyOpaqueSurfaceChild(child, color);
        }
    }

    private static void ApplyOpaqueSurfaceChild(Control control, Color color)
    {
        if (!(control is SoftButton) && !(control is SoftInputPanel) &&
            !(control is TextBox) && !(control is ComboBox) && !(control is ListBox))
        {
            control.BackColor = color;
            CheckBox checkBox = control as CheckBox;
            if (checkBox != null)
            {
                checkBox.UseVisualStyleBackColor = false;
            }
        }

        foreach (Control child in control.Controls)
        {
            if (child is SoftCardPanel)
            {
                continue;
            }
            ApplyOpaqueSurfaceChild(child, color);
        }
    }

    private static TableLayoutPanel NewCard()
    {
        SoftCardPanel card = new SoftCardPanel();
        card.Dock = DockStyle.Top;
        card.AutoSize = true;
        card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        card.ColumnCount = 1;
        card.Padding = new Padding(18, 15, 18, 15);
        card.Margin = new Padding(0, 0, 0, 14);
        card.FillColor = Color.FromArgb(255, 253, 255);
        card.BackColor = card.FillColor;
        card.BorderColor = Color.FromArgb(246, 212, 231);
        card.ShadowColor = Color.FromArgb(22, 220, 155, 190);
        card.Radius = 18;
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        return card;
    }

    private static Label NewSectionTitle(string chinese, string english)
    {
        Label label = new Label();
        label.Text = NativeLocalizationService.Text(chinese, english);
        label.AutoSize = true;
        label.Font = NewSectionFont(10.75F, FontStyle.Bold);
        label.ForeColor = Color.FromArgb(104, 58, 105);
        label.Margin = new Padding(0, 0, 0, 6);
        return label;
    }

    private static string L(string chinese, string english)
    {
        return NativeLocalizationService.Text(chinese, english);
    }

    private static Label NewHintLabel(string text)
    {
        Label label = new Label();
        label.Text = NativeLocalizationService.Known(text);
        label.AutoSize = true;
        label.MaximumSize = new Size(1040, 0);
        label.Font = NewHintFont(9.25F, FontStyle.Regular);
        label.ForeColor = HintTextColor;
        label.Margin = new Padding(0, 0, 0, 10);
        return label;
    }

    private static TableLayoutPanel NewDetectionSummaryPanel()
    {
        SoftCardPanel panel = new SoftCardPanel();
        panel.Dock = DockStyle.Top;
        panel.AutoSize = true;
        panel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        panel.ColumnCount = 1;
        panel.Padding = new Padding(12, 10, 12, 10);
        panel.Margin = new Padding(0, 4, 0, 0);
        panel.FillColor = Color.FromArgb(255, 249, 253);
        panel.FillColor2 = Color.Empty;
        panel.BackColor = panel.FillColor;
        panel.BorderColor = Color.FromArgb(248, 207, 229);
        panel.ShadowColor = Color.FromArgb(14, 220, 155, 190);
        panel.Radius = 14;
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        return panel;
    }

    private static Label NewDetectionLine(string text, bool title)
    {
        Label label = new Label();
        label.Text = NativeLocalizationService.LocalizeDisplayText(text);
        label.AutoSize = true;
        label.MaximumSize = new Size(680, 0);
        label.Font = title ? NewSectionFont(9.75F, FontStyle.Bold) : NewHintFont(9F, FontStyle.Regular);
        label.ForeColor = title ? Color.FromArgb(104, 58, 105) : DetectionHintTextColor;
        label.Margin = title ? new Padding(0, 0, 0, 5) : new Padding(0, 1, 0, 3);
        return label;
    }

    private static Label NewOptionReasonLabel(string text)
    {
        Label label = new Label();
        label.Text = NativeLocalizationService.LocalizeDisplayText(text);
        label.AutoSize = true;
        label.MaximumSize = new Size(500, 0);
        label.Font = NewHintFont(8.75F, FontStyle.Regular);
        label.ForeColor = OptionReasonTextColor;
        label.Margin = new Padding(24, -6, 0, 7);
        label.Visible = !string.IsNullOrWhiteSpace(text);
        return label;
    }

    private static Label NewLabel(string chinese, string english)
    {
        Label label = new Label();
        label.Text = NativeLocalizationService.Text(chinese, english);
        label.AutoSize = true;
        label.Font = NewBodyFont(9.5F, FontStyle.Regular);
        label.ForeColor = Color.FromArgb(82, 58, 86);
        label.Margin = new Padding(0, 6, 0, 4);
        return label;
    }

    private static TextBox NewTextBox()
    {
        TextBox box = new TextBox();
        box.Dock = DockStyle.Fill;
        box.Margin = new Padding(0);
        box.BorderStyle = BorderStyle.None;
        box.BackColor = Color.FromArgb(255, 252, 255);
        box.ForeColor = Color.FromArgb(54, 42, 62);
        box.Font = NewBodyFont(9.5F, FontStyle.Regular);
        return box;
    }

    private static Control NewTextBoxHost(TextBox box)
    {
        SoftInputPanel host = new SoftInputPanel();
        int preferredHeight = TextRenderer.MeasureText("路径 Path", box.Font).Height + host.Padding.Top + host.Padding.Bottom + 6;
        if (preferredHeight > host.Height)
        {
            host.Height = preferredHeight;
            host.MinimumSize = new Size(0, preferredHeight);
        }
        host.Dock = DockStyle.Fill;
        host.Margin = new Padding(0, 2, 12, 10);
        host.Controls.Add(box);
        return host;
    }

    private static Button NewButton(string text, int width, bool primary)
    {
        SoftButton button = new SoftButton();
        button.Text = NativeLocalizationService.Known(text);
        button.Width = width;
        button.Height = 38;
        button.Margin = new Padding(0, 0, 10, 10);
        button.PrimaryStyle = primary;
        button.Font = NewControlFont(9.5F, FontStyle.Regular);
        return button;
    }

    private static TableLayoutPanel NewActionGroup(string chinese, string english, int columns, int rows, out TableLayoutPanel buttonGrid)
    {
        TableLayoutPanel group = new TableLayoutPanel();
        group.Dock = DockStyle.Fill;
        group.AutoSize = true;
        group.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        group.ColumnCount = 1;
        group.RowCount = 2;
        group.Margin = new Padding(0);
        group.Padding = new Padding(0);
        group.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        group.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        group.RowStyles.Add(new RowStyle(SizeType.Absolute, rows * 48F));

        Label groupTitle = new Label();
        groupTitle.Text = NativeLocalizationService.Text(chinese, english);
        groupTitle.AutoSize = true;
        groupTitle.Font = NewControlFont(9.25F, FontStyle.Bold);
        groupTitle.ForeColor = Color.FromArgb(116, 72, 116);
        groupTitle.Margin = new Padding(4, 0, 0, 8);
        group.Controls.Add(groupTitle, 0, 0);

        buttonGrid = new TableLayoutPanel();
        buttonGrid.Dock = DockStyle.Fill;
        buttonGrid.ColumnCount = columns;
        buttonGrid.RowCount = rows;
        buttonGrid.Margin = new Padding(0);
        buttonGrid.Padding = new Padding(0);
        for (int column = 0; column < columns; column++)
        {
            buttonGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / columns));
        }
        for (int row = 0; row < rows; row++)
        {
            buttonGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F / rows));
        }
        group.Controls.Add(buttonGrid, 0, 1);
        return group;
    }

    private static void AddActionGridButton(TableLayoutPanel grid, Button button, int index)
    {
        int column = index % grid.ColumnCount;
        int row = index / grid.ColumnCount;
        button.Dock = DockStyle.Fill;
        button.Margin = new Padding(4, 0, 4, 10);
        grid.Controls.Add(button, column, row);
    }

    private static CheckBox NewCheckBox(string text)
    {
        CheckBox box = new CheckBox();
        box.Text = NativeLocalizationService.Known(text);
        box.AutoSize = true;
        box.Margin = new Padding(0, 5, 18, 9);
        box.Font = NewBodyFont(9.5F, FontStyle.Regular);
        box.ForeColor = Color.FromArgb(76, 56, 82);
        return box;
    }

    private static FlowLayoutPanel NewFlowPanel()
    {
        FlowLayoutPanel panel = new FlowLayoutPanel();
        panel.Dock = DockStyle.Top;
        panel.AutoSize = true;
        panel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        panel.WrapContents = true;
        panel.Margin = new Padding(0, 0, 0, 0);
        panel.Padding = new Padding(0);
        return panel;
    }

    private static TableLayoutPanel NewFieldGrid()
    {
        TableLayoutPanel grid = new TableLayoutPanel();
        grid.Dock = DockStyle.Top;
        grid.AutoSize = true;
        grid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        grid.ColumnCount = 2;
        grid.Margin = new Padding(0);
        grid.Padding = new Padding(0);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130F));
        return grid;
    }

    private static TableLayoutPanel NewOptionsGrid()
    {
        TableLayoutPanel grid = new TableLayoutPanel();
        grid.Dock = DockStyle.Top;
        grid.AutoSize = true;
        grid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        grid.ColumnCount = 1;
        grid.Margin = new Padding(0);
        grid.Padding = new Padding(0);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        return grid;
    }

    private void EnableDrop(TextBox box, bool allowAppPath)
    {
        box.AllowDrop = true;
        box.DragEnter += delegate(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effect = DragDropEffects.Copy;
            }
        };
        box.DragDrop += delegate(object sender, DragEventArgs e)
        {
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0)
            {
                return;
            }
            string path = files[0];
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (box == imageBox)
            {
                if (!IsImageExtension(ext))
                {
                    ShowError("这里需要拖入图片或 ICO。 / Drop an image or ICO file here.");
                    return;
                }
            }
            else if (allowAppPath && box == appBox)
            {
                if (ext != ".lnk" && ext != ".exe")
                {
                    ShowError("这里需要拖入 .lnk 快捷方式或 EXE。 / Drop a .lnk shortcut or EXE here.");
                    return;
                }
            }
            box.Text = path;
            if (object.ReferenceEquals(box, appBox))
            {
                AutoDetectTarget(false);
            }
        };
    }

    private void AutoDetectTarget(bool appendLog)
    {
        string path = GetAppPathOrEmpty();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(NormalizePath(path)))
        {
            ResetDetectionUi("自动识别：等待选择目标应用 / Auto detection: waiting for target app");
            return;
        }

        path = NormalizePath(path);
        string depth = GetExperimentalDepthValue();
        if (lastDetectionInfo != null &&
            string.Equals(lastDetectionPath, path, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(lastDetectionDepth, depth, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(lastDetectionFingerprint, BuildDetectionFingerprint(path, lastDetectionInfo), StringComparison.Ordinal))
        {
            if (appendLog)
            {
                AppendLog("[INFO] 目标识别结果未变化，已复用当前预检查快照。 / Target detection is unchanged; the current precheck snapshot was reused.");
            }
            return;
        }

        DetectionInfo nativeInfo;
        string nativeReport;
        if (NativeAppDetectionService.TryDetect(path, depth, out nativeInfo, out nativeReport))
        {
            ApplyDetectionInfo(nativeInfo);
            lastDetectionPath = path;
            lastDetectionDepth = depth;
            lastDetectionFingerprint = BuildDetectionFingerprint(path, nativeInfo);
            if (appendLog)
            {
                AppendLog(nativeReport);
            }
            return;
        }

        ResetDetectionUi("原生核心暂不支持此目标 / Unsupported by Native Core");
        AppendLog("[WARN] 原生核心无法安全识别此目标，未启动 PowerShell 兼容后端。 / Native Core could not safely classify this target; no PowerShell compatibility process was started.");
    }

    private static string BuildDetectionFingerprint(string inputPath, DetectionInfo info)
    {
        StringBuilder builder = new StringBuilder();
        AppendDetectionFileStamp(builder, inputPath);
        builder.Append('|');
        AppendDetectionFileStamp(builder, info == null ? string.Empty : info.ResolvedExe);
        return builder.ToString();
    }

    private static void AppendDetectionFileStamp(StringBuilder builder, string path)
    {
        try
        {
            string full = NormalizePath(path);
            builder.Append(full.ToLowerInvariant());
            if (!File.Exists(full))
            {
                builder.Append("|missing");
                return;
            }
            FileInfo file = new FileInfo(full);
            builder.Append('|').Append(file.Length).Append('|').Append(file.LastWriteTimeUtc.Ticks);
        }
        catch
        {
            builder.Append("<invalid>");
        }
    }

    private void ResetDetectionUi(string text)
    {
        ResetOptionPresentation();
        detectionLabel.Text = L("自动识别", "Auto detection");
        detectionTypeLabel.Text = string.IsNullOrWhiteSpace(text)
            ? L("类型：等待选择目标应用", "Type: waiting for target app")
            : L("类型：", "Type: ") + NativeLocalizationService.LocalizeDisplayText(text);
        detectionMechanismLabel.Text = L("机制：-", "Mechanism: -");
        detectionRiskLabel.Text = L("风险：-", "Risk: -");
        detectionRecommendedLabel.Text = L("推荐：-", "Recommended: -");
        detectionDisabledLabel.Text = L("禁用：-", "Disabled: -");
        detectionEvidenceLabel.Text = L("证据：-", "Evidence: -");
        ClearOptionReasonLabels();
        lastDetectionInfo = null;
        lastDetectionPath = string.Empty;
        lastDetectionDepth = string.Empty;
        lastDetectionFingerprint = string.Empty;
        detectionLabel.ForeColor = Color.FromArgb(118, 74, 116);
        detectionRiskLabel.ForeColor = DetectionHintTextColor;
        detectionDisabledLabel.ForeColor = DetectionHintTextColor;
        applyButton.Enabled = true;
        selectAllBox.Enabled = !storeMode;
        patchExeBox.Enabled = !storeMode;
        patchRuntimeBox.Enabled = !storeMode;
        experimentalAssetsBox.Enabled = !storeMode;
        experimentalStoreBox.Enabled = !storeMode;
        if (storeMode)
        {
            selectAllBox.Checked = false;
            patchExeBox.Checked = false;
            patchRuntimeBox.Checked = false;
            experimentalAssetsBox.Checked = false;
            experimentalStoreBox.Checked = false;
            experimentalDepthBox.Enabled = false;
            SetOptionReason(selectAllReasonLabel, L("Store 版仅提供快捷方式和浏览器 PWA 的安全图标流程。", "The Store edition only provides safe shortcut and browser-PWA icon flows."));
            SetOptionReason(exeOptionReasonLabel, L("Store 版不修改任何 EXE 图标资源。", "The Store edition never patches EXE icon resources."));
            SetOptionReason(runtimeOptionReasonLabel, L("Store 版不修改应用运行时资产。", "The Store edition never modifies application runtime assets."));
            SetOptionReason(experimentalOptionReasonLabel, L("Store 版关闭深度资产扫描和其他应用包写入。", "The Store edition disables deep asset scanning and writes to other app packages."));
        }
        UpdateRefreshRequirement();
        UpdateTargetActionState();
    }

    private void ResetOptionPresentation()
    {
        if (patchExeBox != null)
        {
            patchExeBox.Text = L("同步 EXE 图标资源（任务栏）", "Sync EXE icon resource (taskbar)");
            tips.SetToolTip(patchExeBox, L("同步目标应用自己的 EXE 图标资源，用于任务栏和 Alt+Tab。", "Sync the target application's own EXE icon resource for taskbar and Alt+Tab."));
        }
        if (patchRuntimeBox != null)
        {
            patchRuntimeBox.Text = L("同步运行时资产（托盘）", "Sync runtime assets (tray)");
            tips.SetToolTip(patchRuntimeBox, L("同步应用运行时使用的托盘或小任务栏图标资产。", "Sync runtime icon assets used by tray icons or small task panels."));
        }
    }

    private void UpdateTargetActionState()
    {
        bool hasTarget = false;
        try
        {
            string path = GetAppPathOrEmpty();
            hasTarget = !string.IsNullOrWhiteSpace(path) && File.Exists(path);
        }
        catch
        {
            hasTarget = false;
        }

        bool blocked = lastDetectionInfo != null && string.Equals(lastDetectionInfo.RiskLevel, "blocked", StringComparison.OrdinalIgnoreCase);
        if (storeMode && IsStoreApplyBlocked()) blocked = true;
        bool storeRollbackSupported = !storeMode || IsStoreShortcutOrPwaTarget();
        applyButton.Enabled = hasTarget && !blocked;
        precheckButton.Enabled = hasTarget;
        rollbackLatestButton.Enabled = hasTarget && storeRollbackSupported;
        rollbackSelectedButton.Enabled = hasTarget && storeRollbackSupported;
        refreshBackupsButton.Enabled = hasTarget;
        openExeFolderButton.Enabled = hasTarget;
    }

    private void ClearOptionReasonLabels()
    {
        SetOptionReason(selectAllReasonLabel, "");
        SetOptionReason(exeOptionReasonLabel, "");
        SetOptionReason(runtimeOptionReasonLabel, "");
        SetOptionReason(experimentalOptionReasonLabel, "");
    }

    private static void SetOptionReason(Label label, string reason)
    {
        if (label == null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            label.Text = "";
            label.Visible = false;
            return;
        }

        label.Text = L("原因：", "Reason: ") + NativeLocalizationService.LocalizeDisplayText(reason);
        label.Visible = true;
    }

    private static string BuildDisabledReasonText(DetectionInfo info, params string[] actions)
    {
        if (info == null || actions == null || actions.Length == 0)
        {
            return "";
        }

        List<string> reasons = new List<string>();
        foreach (string action in actions)
        {
            if (info.HasDisabledAction(action))
            {
                string reason = MapDisabledReason(action);
                if (!string.IsNullOrWhiteSpace(reason) && !reasons.Contains(reason))
                {
                    reasons.Add(reason);
                }
            }
        }

        return string.Join("；", reasons.ToArray());
    }

    private static string MapAppKindLabel(string appKind)
    {
        string value = NormalizeToken(appKind);
        if (value == "standard-lnk")
        {
            return L("普通快捷方式", "Standard shortcut");
        }
        if (value == "standard-exe")
        {
            return L("标准 EXE", "Standard EXE");
        }
        if (value == "flutter")
        {
            return L("Flutter 应用", "Flutter app");
        }
        if (value == "squirrel")
        {
            return L("Squirrel / Electron 更新器", "Squirrel / Electron updater");
        }
        if (value == "chrome-pwa")
        {
            return "Chrome PWA";
        }
        if (value == "edge-pwa")
        {
            return "Edge PWA";
        }
        if (value == "electron-nsis" || value == "electron-portable")
        {
            return L("Electron 应用", "Electron app");
        }
        if (value == "dotnet-wpf-winforms")
        {
            return L(".NET 桌面应用", ".NET desktop app");
        }
        if (value == "wsl-ollama")
        {
            return L("WSL / Ollama 启动器", "WSL / Ollama launcher");
        }
        if (value == "system-launcher")
        {
            return L("系统启动器", "System launcher");
        }
        if (value == "protected-system-exe")
        {
            return L("受保护系统 EXE", "Protected system EXE");
        }
        if (value == "broken-lnk")
        {
            return L("失效快捷方式", "Broken shortcut");
        }
        if (value == "msix-uwp" || value == "msix-uwp-store" || value == "msix-store")
        {
            return L("MSIX / Store 应用", "MSIX / Store app");
        }
        if (value == "generic-assets")
        {
            return L("通用资源应用", "Generic asset app");
        }
        if (value == "unsupported")
        {
            return L("暂不支持", "Unsupported");
        }

        return string.IsNullOrWhiteSpace(appKind) ? L("未知机制", "Unknown mechanism") : appKind;
    }

    private static string MapRiskLabel(string riskLevel)
    {
        string value = NormalizeToken(riskLevel);
        if (value == "safe")
        {
            return L("安全", "Safe");
        }
        if (value == "normal")
        {
            return L("普通", "Normal");
        }
        if (value == "elevated")
        {
            return L("较高风险", "Elevated risk");
        }
        if (value == "caution" || value == "warning")
        {
            return L("谨慎", "Caution");
        }
        if (value == "experimental")
        {
            return L("实验", "Experimental");
        }
        if (value == "high")
        {
            return L("高风险", "High risk");
        }
        if (value == "blocked")
        {
            return L("不建议修改", "Modification blocked");
        }

        return string.IsNullOrWhiteSpace(riskLevel) ? L("未知", "Unknown") : riskLevel;
    }

    private static string MapActionLabel(string action)
    {
        string value = NormalizeToken(action);
        if (value == "shortcut-icon")
        {
            return L("只改快捷方式", "Shortcut icon only");
        }
        if (value == "exe-resource")
        {
            return L("同步 EXE 图标资源", "Sync EXE icon resource");
        }
        if (value == "runtime-assets")
        {
            return L("同步运行时图标资产", "Sync runtime icon assets");
        }
        if (value == "refresh-cache")
        {
            return L("刷新图标缓存", "Refresh icon cache");
        }
        if (value == "pwa-icon-source")
        {
            return L("同步 PWA 图标源", "Sync PWA icon source");
        }
        if (value == "squirrel-app-icon")
        {
            return L("同步 Squirrel app.ico", "Sync Squirrel app.ico");
        }
        if (value == "generic-named-assets")
        {
            return L("同步命名白名单资产", "Sync allowlisted assets");
        }
        if (value == "msix-visual-assets")
        {
            return L("MSIX 视觉资产（实验）", "MSIX visual assets (experimental)");
        }
        if (value == "repair-shortcut-target")
        {
            return L("先修复快捷方式目标", "Repair shortcut target first");
        }

        return string.IsNullOrWhiteSpace(action) ? "" : action.Trim();
    }

    private static string MapDisabledReason(string action)
    {
        string value = NormalizeToken(action);
        if (value == "exe-resource")
        {
            return L("EXE 图标资源不适合当前目标", "EXE icon resources are not suitable for this target");
        }
        if (value == "shortcut-icon")
        {
            return L("MSIX / Store 外壳快捷方式可能被系统忽略或重建，默认只诊断", "MSIX / Store shell shortcuts may be ignored or rebuilt; diagnostics only by default");
        }
        if (value == "host-exe-resource")
        {
            return L("宿主 EXE 不应修改，例如浏览器、Update.exe 或系统启动器", "Shared host EXEs such as browsers, Update.exe, and system launchers must not be modified");
        }
        if (value == "runtime-assets")
        {
            return L("未识别到可安全同步的运行时图标资产", "No runtime icon assets were identified as safe to synchronize");
        }
        if (value == "system-exe-write")
        {
            return L("系统 EXE 禁止写入，仅允许快捷方式级修改", "System EXEs are write-protected; shortcut-only changes are allowed");
        }
        if (value == "pwa-icon-source")
        {
            return L("未找到可安全替换的 PWA 源图标", "No PWA source icon was found that can be safely replaced");
        }
        if (value == "msix-visual-assets")
        {
            return L("MSIX / Store 应用属于极高风险实验项", "MSIX / Store apps are a very high-risk experiment");
        }
        if (value == "generic-named-assets")
        {
            return L("通用资源扫描未开启或未命中安全白名单", "Generic resource scanning is disabled or found no safe allowlist match");
        }
        if (value == "target-repair-required")
        {
            return L("快捷方式目标不存在，必须先修复或重新创建快捷方式", "The shortcut target is missing; repair or recreate the shortcut first");
        }

        return string.IsNullOrWhiteSpace(action) ? "" : action.Trim();
    }

    private static string FormatActionList(string values, bool disabled)
    {
        string[] parts = SplitCsv(values);
        if (parts.Length == 0)
        {
            return L("无", "None");
        }

        List<string> mapped = new List<string>();
        foreach (string part in parts)
        {
            string text = disabled ? MapDisabledReason(part) : MapActionLabel(part);
            if (!string.IsNullOrWhiteSpace(text))
            {
                mapped.Add(text);
            }
        }

        return mapped.Count == 0 ? L("无", "None") : string.Join(NativeLocalizationService.IsChinese ? "；" : "; ", mapped.ToArray());
    }

    private static string[] SplitCsv(string values)
    {
        if (string.IsNullOrWhiteSpace(values))
        {
            return new string[0];
        }

        List<string> result = new List<string>();
        string[] parts = values.Split(',');
        foreach (string part in parts)
        {
            string item = part.Trim();
            if (item.Length > 0 && item != "<none>")
            {
                result.Add(item);
            }
        }

        return result.ToArray();
    }

    private static string NormalizeToken(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "" : value.Trim().ToLowerInvariant();
    }

    private static string CompactPathForUi(string path, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "<none>";
        }
        if (path.Length <= maxLength)
        {
            return path;
        }

        try
        {
            string root = Path.GetPathRoot(path);
            string name = Path.GetFileName(path);
            if (!string.IsNullOrWhiteSpace(root) && !string.IsNullOrWhiteSpace(name))
            {
                string compact = root + "..." + Path.DirectorySeparatorChar + name;
                if (compact.Length <= maxLength)
                {
                    return compact;
                }
            }
        }
        catch
        {
        }

        int tailLength = Math.Min(maxLength - 6, path.Length);
        if (tailLength <= 0)
        {
            return path;
        }

        return "..." + path.Substring(path.Length - tailLength);
    }

    private static string GetMechanismName(string mechanismRule)
    {
        if (string.IsNullOrWhiteSpace(mechanismRule))
        {
            return "unknown";
        }
        int separator = mechanismRule.IndexOf(':');
        if (separator > 0)
        {
            return mechanismRule.Substring(0, separator).Trim();
        }
        return mechanismRule.Trim();
    }

    private static DetectionInfo ParseDetectionInfo(string output)
    {
        DetectionInfo info = new DetectionInfo();
        if (string.IsNullOrWhiteSpace(output))
        {
            return info;
        }

        string[] lines = output.Replace("\r\n", "\n").Split('\n');
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            int colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            string key = line.Substring(0, colon).Trim();
            string value = line.Substring(colon + 1).Trim();
            if (string.Equals(key, "AppKind", StringComparison.OrdinalIgnoreCase))
            {
                info.AppKind = value;
            }
            else if (string.Equals(key, "ExecutionKind", StringComparison.OrdinalIgnoreCase))
            {
                info.ExecutionKind = value;
            }
            else if (string.Equals(key, "Confidence", StringComparison.OrdinalIgnoreCase))
            {
                info.Confidence = value;
            }
            else if (string.Equals(key, "RiskLevel", StringComparison.OrdinalIgnoreCase))
            {
                info.RiskLevel = value;
            }
            else if (string.Equals(key, "OperationRisk", StringComparison.OrdinalIgnoreCase))
            {
                info.OperationRisk = value;
            }
            else if (string.Equals(key, "SignatureStatus", StringComparison.OrdinalIgnoreCase))
            {
                info.SignatureStatus = value;
            }
            else if (string.Equals(key, "SignerSubject", StringComparison.OrdinalIgnoreCase))
            {
                info.SignerSubject = value;
            }
            else if (string.Equals(key, "SignatureStatusCode", StringComparison.OrdinalIgnoreCase))
            {
                info.SignatureStatusCode = value;
            }
            else if (string.Equals(key, "ExpectedSignatureImpact", StringComparison.OrdinalIgnoreCase))
            {
                info.ExpectedSignatureImpact = value;
            }
            else if (string.Equals(key, "RecommendedActions", StringComparison.OrdinalIgnoreCase))
            {
                info.RecommendedActions = value;
            }
            else if (string.Equals(key, "DisabledActions", StringComparison.OrdinalIgnoreCase))
            {
                info.DisabledActions = value;
            }
            else if (string.Equals(key, "MechanismRule", StringComparison.OrdinalIgnoreCase))
            {
                info.MechanismRule = value;
            }
            else if (string.Equals(key, "MechanismStableStrategy", StringComparison.OrdinalIgnoreCase))
            {
                info.MechanismStableStrategy = value;
            }
            else if (string.Equals(key, "MechanismDisabledReason", StringComparison.OrdinalIgnoreCase))
            {
                info.MechanismDisabledReason = value;
            }
            else if (string.Equals(key, "MechanismRollback", StringComparison.OrdinalIgnoreCase))
            {
                info.MechanismRollback = value;
            }
            else if (string.Equals(key, "MechanismUpdateRisk", StringComparison.OrdinalIgnoreCase))
            {
                info.MechanismUpdateRisk = value;
            }
            else if (string.Equals(key, "Resolved EXE", StringComparison.OrdinalIgnoreCase))
            {
                info.ResolvedExe = value;
            }
            else if (string.Equals(key, "Detection reason", StringComparison.OrdinalIgnoreCase))
            {
                info.Reason = value;
            }
            else if (string.Equals(key, "Backup root", StringComparison.OrdinalIgnoreCase))
            {
                info.BackupRoot = value;
            }
        }

        return info;
    }

    private void ApplyDetectionInfo(DetectionInfo info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.AppKind))
        {
            ResetDetectionUi(L("自动识别：未能识别目标机制", "Auto detection: unknown target mechanism"));
            return;
        }

        lastDetectionInfo = info;
        if (string.IsNullOrWhiteSpace(info.MechanismRule) ||
            string.IsNullOrWhiteSpace(info.MechanismStableStrategy) ||
            string.IsNullOrWhiteSpace(info.MechanismRollback) ||
            string.IsNullOrWhiteSpace(info.MechanismUpdateRisk))
        {
            DetectionInfo mechanismProfile = NativeAppDetectionService.CreateMechanismProfile(info.AppKind, info.RiskLevel);
            if (string.IsNullOrWhiteSpace(info.MechanismRule)) info.MechanismRule = mechanismProfile.MechanismRule;
            if (string.IsNullOrWhiteSpace(info.MechanismStableStrategy)) info.MechanismStableStrategy = mechanismProfile.MechanismStableStrategy;
            if (string.IsNullOrWhiteSpace(info.MechanismDisabledReason)) info.MechanismDisabledReason = mechanismProfile.MechanismDisabledReason;
            if (string.IsNullOrWhiteSpace(info.MechanismRollback)) info.MechanismRollback = mechanismProfile.MechanismRollback;
            if (string.IsNullOrWhiteSpace(info.MechanismUpdateRisk)) info.MechanismUpdateRisk = mechanismProfile.MechanismUpdateRisk;
        }
        updatingOptionsFromDetection = true;
        optionsCard.SuspendLayout();
        optionsGrid.SuspendLayout();
        contentStack.SuspendLayout();
        try
        {
            ResetOptionPresentation();
            applyButton.Enabled = true;
            selectAllBox.Checked = false;
            patchExeBox.Checked = false;
            patchRuntimeBox.Checked = false;
            experimentalAssetsBox.Checked = false;
            experimentalDepthBox.Enabled = false;
            experimentalStoreBox.Checked = false;

            selectAllBox.Enabled = true;
            patchExeBox.Enabled = true;
            patchRuntimeBox.Enabled = true;
            experimentalAssetsBox.Enabled = true;
            experimentalStoreBox.Enabled = !storeMode;
            ClearOptionReasonLabels();

            bool pwaTarget = string.Equals(info.AppKind, "chrome-pwa", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(info.AppKind, "edge-pwa", StringComparison.OrdinalIgnoreCase);
            bool disableExe = info.HasDisabledAction("exe-resource") ||
                info.HasDisabledAction("host-exe-resource") ||
                info.HasDisabledAction("system-exe-write");
            bool disableRuntime = !pwaTarget && (info.HasDisabledAction("runtime-assets") ||
                info.HasDisabledAction("system-exe-write"));
            bool disableExperimentalAssets = disableRuntime ||
                info.HasDisabledAction("generic-named-assets");
            bool disableMsixStore = info.HasDisabledAction("msix-visual-assets");

            if (info.HasRecommendedAction("exe-resource"))
            {
                patchExeBox.Checked = true;
            }
            if (info.HasRecommendedAction("runtime-assets"))
            {
                patchExeBox.Checked = true;
                patchRuntimeBox.Checked = true;
            }
            if (info.HasRecommendedAction("msix-visual-assets"))
            {
                experimentalStoreBox.Checked = true;
            }
            if (info.HasRecommendedAction("refresh-cache"))
            {
                refreshCacheBox.Checked = true;
            }

            if (disableExe)
            {
                patchExeBox.Checked = false;
                patchExeBox.Enabled = false;
                selectAllBox.Enabled = false;
                SetOptionReason(exeOptionReasonLabel, BuildDisabledReasonText(info, "target-repair-required", "host-exe-resource", "system-exe-write", "exe-resource"));
                SetOptionReason(selectAllReasonLabel, info.HasDisabledAction("target-repair-required")
                    ? L("快捷方式目标 EXE 不存在，必须先修复或重新创建快捷方式。", "The shortcut target EXE is missing; repair or recreate the shortcut first.")
                    : pwaTarget
                        ? L("PWA 使用专用图标源同步流程，不修改共享浏览器 EXE。", "PWA uses a dedicated icon-source flow; the shared browser EXE is not modified.")
                        : L("当前目标有被禁用的增强项，已关闭一键全选。", "Enhanced options are partly disabled for this target."));
            }
            if (pwaTarget)
            {
                patchRuntimeBox.Text = L("同步 PWA 图标源和快捷方式（推荐）", "Sync PWA icon source and shortcuts (recommended)");
                tips.SetToolTip(patchRuntimeBox, L("同步该 PWA 的源 ICO、二进制 MD5、桌面快捷方式和浏览器内部快捷方式；不会修改 Chrome/Edge EXE。", "Sync the PWA source ICO, binary MD5, desktop shortcut, and internal shortcut without modifying Chrome/Edge EXE."));
                patchRuntimeBox.Checked = true;
                patchRuntimeBox.Enabled = false;
                SetOptionReason(runtimeOptionReasonLabel, L("将备份并同步 PWA 专属图标源、MD5 和快捷方式；浏览器宿主保持不变。", "The dedicated PWA icon source, MD5, and shortcuts will be backed up and synchronized; the browser host remains unchanged."));
            }
            if (disableRuntime)
            {
                patchRuntimeBox.Checked = false;
                patchRuntimeBox.Enabled = false;
                SetOptionReason(runtimeOptionReasonLabel, BuildDisabledReasonText(info, "target-repair-required", "runtime-assets", "system-exe-write"));
            }
            if (disableExperimentalAssets)
            {
                experimentalAssetsBox.Checked = false;
                experimentalAssetsBox.Enabled = false;
                experimentalDepthBox.Enabled = false;
                SetOptionReason(experimentalOptionReasonLabel, BuildDisabledReasonText(info, "target-repair-required", "runtime-assets", "system-exe-write", "generic-named-assets", "msix-visual-assets"));
            }
            if (disableMsixStore)
            {
                experimentalStoreBox.Checked = false;
                experimentalStoreBox.Enabled = false;
                SetOptionReason(experimentalOptionReasonLabel, BuildDisabledReasonText(info, "target-repair-required", "runtime-assets", "system-exe-write", "generic-named-assets", "msix-visual-assets"));
            }

            if (string.Equals(info.RiskLevel, "blocked", StringComparison.OrdinalIgnoreCase))
            {
                applyButton.Enabled = false;
            }
            ApplyStoreDetectionPolicy(info, pwaTarget);
        }
        finally
        {
            updatingOptionsFromDetection = false;
            optionsGrid.ResumeLayout(false);
            optionsCard.ResumeLayout(false);
            contentStack.ResumeLayout(false);
            optionsGrid.PerformLayout();
            optionsCard.PerformLayout();
            contentStack.PerformLayout();
            optionsCard.Invalidate(true);
        }

        string appKindLabel = MapAppKindLabel(info.AppKind);
        string riskLabel = MapRiskLabel(info.RiskLevel);
        string recommended = FormatActionList(info.RecommendedActions, false);
        string disabled = FormatActionList(info.DisabledActions, true);
        string confidence = string.IsNullOrWhiteSpace(info.Confidence) ? L("未知", "Unknown") : info.Confidence;
        string reason = string.IsNullOrWhiteSpace(info.Reason) ? L("未提供识别原因", "No detection reason supplied") : info.Reason;
        string exe = CompactPathForUi(info.ResolvedExe, 74);
        string mechanismText = string.IsNullOrWhiteSpace(info.MechanismStableStrategy) ? "<none>" : info.MechanismStableStrategy;
        string mechanismName = GetMechanismName(info.MechanismRule);

        detectionLabel.Text = L("自动识别：", "Auto detection: ") + appKindLabel;
        detectionTypeLabel.Text = L("类型：", "Type: ") + appKindLabel + " (" + info.AppKind + ")";
        detectionMechanismLabel.Text = L("机制：", "Mechanism: ") + mechanismName + " · " + mechanismText;
        string operationRisk = string.IsNullOrWhiteSpace(info.OperationRisk) ? info.RiskLevel : info.OperationRisk;
        detectionRiskLabel.Text = L("机制风险：", "Mechanism risk: ") + riskLabel + " · " + L("操作风险：", "Operation risk: ") + MapRiskLabel(operationRisk) + " · " + L("置信度：", "Confidence: ") + confidence;
        detectionRecommendedLabel.Text = L("推荐：", "Recommended: ") + recommended;
        detectionDisabledLabel.Text = L("禁用原因：", "Disabled reasons: ") + disabled;
        detectionEvidenceLabel.Text = L("证据：", "Evidence: ") + reason + " · EXE: " + exe + " · " + L("签名：", "Signature: ") + EmptyToNone(info.SignatureStatus) + " · " + L("发布者：", "Signer: ") + CompactPathForUi(EmptyToNone(info.SignerSubject), 52);
        detectionLabel.ForeColor = string.Equals(info.RiskLevel, "blocked", StringComparison.OrdinalIgnoreCase)
            ? Color.FromArgb(150, 58, 88)
            : Color.FromArgb(98, 62, 108);
        detectionRiskLabel.ForeColor = string.Equals(info.RiskLevel, "blocked", StringComparison.OrdinalIgnoreCase)
            ? Color.FromArgb(150, 58, 88)
            : DetectionHintTextColor;
        detectionDisabledLabel.ForeColor = string.IsNullOrWhiteSpace(info.DisabledActions)
            ? DetectionHintTextColor
            : Color.FromArgb(142, 70, 112);
        UpdateRefreshRequirement();
        UpdateTargetActionState();
    }

    private void ApplyStoreDetectionPolicy(DetectionInfo info, bool pwaTarget)
    {
        if (!storeMode || info == null) return;

        experimentalStoreBox.Checked = false;
        experimentalStoreBox.Enabled = false;
        if (info.HasDisabledAction("target-repair-required"))
        {
            selectAllBox.Checked = false;
            selectAllBox.Enabled = false;
            patchExeBox.Checked = false;
            patchExeBox.Enabled = false;
            patchRuntimeBox.Checked = false;
            patchRuntimeBox.Enabled = false;
            experimentalAssetsBox.Checked = false;
            experimentalAssetsBox.Enabled = false;
            experimentalDepthBox.Enabled = false;
            return;
        }
        string inputPath = GetAppPathOrEmpty();
        bool inputProtected = !string.IsNullOrWhiteSpace(inputPath) && NativeDistributionService.IsProtectedLocation(inputPath);
        bool exeBlocked = !pwaTarget && !string.IsNullOrWhiteSpace(info.ResolvedExe);
        if (inputProtected)
        {
            selectAllBox.Checked = false;
            selectAllBox.Enabled = false;
            patchExeBox.Checked = false;
            patchExeBox.Enabled = false;
            patchRuntimeBox.Checked = false;
            patchRuntimeBox.Enabled = false;
            experimentalAssetsBox.Checked = false;
            experimentalAssetsBox.Enabled = false;
            experimentalDepthBox.Enabled = false;
            SetOptionReason(selectAllReasonLabel, L("Store 安全模式不写入公共桌面、公共开始菜单、Program Files、Windows 或其他受保护位置。", "Store safe mode does not write to the Public Desktop, shared Start Menu, Program Files, Windows, or other protected locations."));
            SetOptionReason(exeOptionReasonLabel, L("目标位于受保护位置；不会申请 UAC。", "The target is protected; UAC will not be requested."));
            SetOptionReason(runtimeOptionReasonLabel, L("受保护位置中的运行时资产不会被修改。", "Runtime assets in protected locations are not modified."));
            SetOptionReason(experimentalOptionReasonLabel, L("Store 发行版禁用受保护目录和 MSIX/UWP 写入。", "The Store edition blocks protected-directory and MSIX/UWP writes."));
            return;
        }

        if (exeBlocked)
        {
            selectAllBox.Checked = false;
            selectAllBox.Enabled = false;
            patchExeBox.Checked = false;
            patchExeBox.Enabled = false;
            patchRuntimeBox.Checked = false;
            patchRuntimeBox.Enabled = false;
            experimentalAssetsBox.Checked = false;
            experimentalAssetsBox.Enabled = false;
            experimentalDepthBox.Enabled = false;
            SetOptionReason(selectAllReasonLabel, L("Store 版仅允许快捷方式或浏览器 PWA 图标流程，已关闭所有程序本体增强项。", "The Store edition only allows shortcut or browser-PWA icon flows; all app-binary enhancements are disabled."));
            SetOptionReason(exeOptionReasonLabel, L("Store 版不修改任何 EXE；若输入为用户快捷方式，仍可使用基础图标方案。", "The Store edition never patches any EXE; a user shortcut can still use shortcut-only mode."));
            SetOptionReason(runtimeOptionReasonLabel, L("Store 版不修改 EXE 旁的托盘、框架或运行时图标资产。", "The Store edition does not modify tray, framework, or runtime icon assets beside an EXE."));
            SetOptionReason(experimentalOptionReasonLabel, L("Store 版不执行通用或深度资源扫描写入。", "The Store edition does not perform generic or deep resource-scan writes."));
        }
    }

    private bool IsStoreApplyBlocked()
    {
        if (!storeMode) return false;
        string inputPath = GetAppPathOrEmpty();
        if (string.IsNullOrWhiteSpace(inputPath)) return false;
        if (NativeDistributionService.IsProtectedLocation(inputPath)) return true;
        if (IsNativePwaTarget()) return false;
        bool directExe = string.Equals(Path.GetExtension(inputPath), ".exe", StringComparison.OrdinalIgnoreCase);
        return directExe || UseAdvanced();
    }

    private bool IsStoreShortcutOrPwaTarget()
    {
        if (!storeMode) return true;
        string inputPath = GetAppPathOrEmpty();
        if (string.IsNullOrWhiteSpace(inputPath) || NativeDistributionService.IsProtectedLocation(inputPath)) return false;
        return string.Equals(Path.GetExtension(inputPath), ".lnk", StringComparison.OrdinalIgnoreCase);
    }

    private void ValidateStoreApplyPolicy()
    {
        if (!storeMode) return;
        string inputPath = GetAppPath();
        NativeDistributionService.EnsureStorePathAllowed(inputPath, "modify");
        if (experimentalStoreBox.Checked)
        {
            throw new InvalidOperationException(L("Microsoft Store 发行版不修改其他 MSIX/UWP 应用包。", "The Microsoft Store edition does not modify other MSIX/UWP app packages."));
        }
        if (string.Equals(Path.GetExtension(inputPath), ".exe", StringComparison.OrdinalIgnoreCase))
        {
            NativeDistributionService.EnsureStoreExecutablePatchAllowed(inputPath);
        }
        if (UseAdvanced() && !IsNativePwaTarget())
        {
            string resolvedExe = lastDetectionInfo == null ? string.Empty : lastDetectionInfo.ResolvedExe;
            if (string.IsNullOrWhiteSpace(resolvedExe))
            {
                throw new InvalidOperationException(L("Store 安全模式无法确认真实 EXE，已停止增强操作。", "Store safe mode could not verify the resolved EXE, so the enhanced operation was stopped."));
            }
            NativeDistributionService.EnsureStoreExecutablePatchAllowed(resolvedExe);
        }
    }

    private void BrowseAppPath()
    {
        using (OpenFileDialog dialog = new OpenFileDialog())
        {
            dialog.Title = L("选择快捷方式或程序 EXE", "Select shortcut or program EXE");
            dialog.Filter = "Shortcut or program (*.lnk;*.exe)|*.lnk;*.exe|Shortcut (*.lnk)|*.lnk|Program (*.exe)|*.exe";
            dialog.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                appBox.Text = dialog.FileName;
                AutoDetectTarget(false);
            }
        }
    }

    private void BrowseImagePath()
    {
        using (OpenFileDialog dialog = new OpenFileDialog())
        {
            dialog.Title = L("选择图片或 ICO", "Select image or ICO");
            dialog.Filter = "Images and icons (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico|All files (*.*)|*.*";
            dialog.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                imageBox.Text = dialog.FileName;
            }
        }
    }

    private void BrowseRollbackPath()
    {
        using (OpenFileDialog dialog = new OpenFileDialog())
        {
            dialog.Title = L("选择回滚备份文件", "Select backup file");
            dialog.Filter = "Backup files (*.exe;*.txt)|*.exe;*.txt|All files (*.*)|*.*";
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                rollbackBox.Text = dialog.FileName;
            }
        }
    }

    private void UpdateRefreshRequirement()
    {
        bool requiresRefresh = patchExeBox.Checked || patchRuntimeBox.Checked;
        if (requiresRefresh)
        {
            refreshCacheBox.Checked = true;
            refreshCacheBox.Enabled = false;
            refreshCacheBox.Text = L("刷新 Windows 图标缓存（增强必选）", "Refresh Windows icon cache (required)");
        }
        else
        {
            refreshCacheBox.Enabled = true;
            refreshCacheBox.Text = L("刷新 Windows 图标缓存（增强必选）", "Refresh Windows icon cache (required)");
        }
        if (lastDetectionInfo != null)
        {
            string confidence = string.IsNullOrWhiteSpace(lastDetectionInfo.Confidence) ? L("未知", "Unknown") : lastDetectionInfo.Confidence;
            string operationRisk = NativeAuthenticodeService.GetOperationRisk(lastDetectionInfo.SignatureStatus, patchExeBox.Checked);
            detectionRiskLabel.Text = L("机制风险：", "Mechanism risk: ") + MapRiskLabel(lastDetectionInfo.RiskLevel) + " · " + L("操作风险：", "Operation risk: ") + MapRiskLabel(operationRisk) + " · " + L("置信度：", "Confidence: ") + confidence;
        }
    }

    private void OpenManagedApps()
    {
        using (NativeManagedAppsDialog dialog = new NativeManagedAppsDialog(ReapplyManagedProfile, Icon, Font))
        {
            dialog.ShowDialog(this);
        }
    }

    private void ScanManagedAppsOnStartup()
    {
        try
        {
            NativeManagedAppStatus[] statuses = NativeManagedAppDriftService.ScanAll();
            if (statuses.Length == 0)
            {
                return;
            }
            AppendLog(NativeManagedAppDriftService.BuildReport(statuses));
            int attention = 0;
            int reapply = 0;
            for (int i = 0; i < statuses.Length; i++)
            {
                if (statuses[i] == null || string.Equals(statuses[i].Code, NativeManagedAppDriftService.Current, StringComparison.OrdinalIgnoreCase)) continue;
                attention++;
                if (statuses[i].NeedsReapply) reapply++;
            }
            if (attention == 0)
            {
                statusLabel.Text = L("已管理应用均为当前状态", "Managed apps are current");
                return;
            }
            statusLabel.Text = L("已管理应用需关注：", "Managed apps need attention: ") + attention;
            MessageBox.Show(
                this,
                L("检测到 " + attention + " 个已管理应用需要关注，其中 " + reapply + " 个可安全重应用。工具尚未修改任何文件。请打开“已管理应用”查看。",
                  attention + " managed app(s) need attention; " + reapply + " can be safely reapplied. No files were changed. Open Managed apps for details."),
                L("应用更新检测", "App update detection"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppendLog("[WARN] 已管理应用启动扫描失败 / Startup managed-app scan failed: " + ex.Message);
        }
    }

    private string ReapplyManagedProfile(NativeManagedAppProfile profile)
    {
        NativeManagedAppStatus status = NativeManagedAppDriftService.Scan(profile);
        if (!status.CanReapply)
        {
            throw new InvalidOperationException(status.DisplayStatus + ". " + status.Detail);
        }
        if (storeMode)
        {
            NativeDistributionService.EnsureStorePathAllowed(profile.InputPath, "modify");
            bool shortcutInput = string.Equals(Path.GetExtension(profile.InputPath), ".lnk", StringComparison.OrdinalIgnoreCase);
            if (!shortcutInput || profile.PatchExe || profile.PatchRuntimeAssets || profile.ExperimentalAssets)
            {
                string resolvedExe = status.Detection == null ? profile.ResolvedExe : status.Detection.ResolvedExe;
                NativeDistributionService.EnsureStoreExecutableMutationAllowed(resolvedExe, "modify");
            }
        }

        StringBuilder confirmation = new StringBuilder();
        confirmation.AppendLine(L("将按原方案重应用图标，并在修改前创建新备份。不会在后台持续监控。继续？", "The saved icon plan will be reapplied after creating a new backup. No background monitoring is enabled. Continue?"));
        confirmation.AppendLine();
        confirmation.AppendLine(L("应用：", "App: ") + profile.DisplayName);
        confirmation.AppendLine(L("状态：", "Status: ") + NativeLocalizationService.LocalizeDisplayText(status.DisplayStatus));
        confirmation.AppendLine(L("范围：", "Scope: ") + profile.ReapplyScope);
        bool signedExe = profile.PatchExe && status.Detection != null && NativeAuthenticodeService.IsSignedStatus(status.Detection.SignatureStatus);
        if (signedExe)
        {
            confirmation.AppendLine();
            confirmation.AppendLine(L("警告：当前 EXE 含数字签名。重应用资源会再次使签名失效；原文件会先备份。", "Warning: the current EXE is signed. Reapplying resources invalidates that signature again; the original is backed up first."));
        }
        DialogResult answer = MessageBox.Show(
            this,
            confirmation.ToString().TrimEnd(),
            signedExe ? L("数字签名风险", "Signature risk") : L("确认重应用", "Confirm reapply"),
            MessageBoxButtons.YesNo,
            signedExe ? MessageBoxIcon.Warning : MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes)
        {
            throw new OperationCanceledException();
        }

        bool requestElevation = !storeMode && !IsAdmin() && (profile.PatchExe || ShortcutLikelyNeedsAdmin(profile.InputPath));
        string output;
        if (requestElevation)
        {
            DialogResult adminAnswer = MessageBox.Show(
                this,
                L("该重应用方案需要一次管理员权限。若取消 UAC，将不会继续修改。", "This reapply needs one administrator request. Cancelling UAC stops the operation without further changes."),
                L("需要管理员权限", "Administrator permission required"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);
            if (adminAnswer != DialogResult.Yes)
            {
                throw new OperationCanceledException();
            }
            output = RunElevatedNativeManagedReapply(profile.Id);
        }
        else
        {
            output = NativeManagedAppReapplyService.Reapply(profile).Output;
        }
        AppendLog(output);
        statusLabel.Text = L("已重应用并更新管理基线", "Reapplied and re-baselined");
        return output;
    }

    private void RecordCurrentManagedProfile(string applyOutput)
    {
        try
        {
            DetectionInfo detection;
            string report;
            if (!NativeAppDetectionService.TryDetect(GetAppPath(), GetExperimentalDepthValue(), out detection, out report) || detection == null)
            {
                AppendLog("[WARN] 图标已应用，但无法建立管理档案：目标重新识别失败。 / Icon applied, but managed profile was not created because the target could not be re-detected.");
                return;
            }
            NativeCompatibilityRule rule = NativeCompatibilityCatalog.GetRule(detection.AppKind);
            if (!rule.CanTrack || !rule.CanReapply)
            {
                AppendLog("[INFO] 当前类型不进入已管理应用 / Current type is not enrolled in managed apps: " + detection.AppKind);
                return;
            }
            bool pwa = string.Equals(detection.AppKind, "chrome-pwa", StringComparison.OrdinalIgnoreCase) || string.Equals(detection.AppKind, "edge-pwa", StringComparison.OrdinalIgnoreCase);
            NativeManagedAppProfile profile = NativeManagedAppProfileService.RecordSuccessfulApply(
                GetAppPath(),
                GetImagePath(),
                runtime.IconStore,
                patchExeBox.Checked && !pwa,
                patchRuntimeBox.Checked && !pwa,
                experimentalAssetsBox.Checked,
                GetExperimentalDepthValue(),
                refreshCacheBox.Checked,
                ExtractBackupFolder(applyOutput),
                detection);
            AppendLog("[OK] 已登记管理档案 / Managed profile saved: " + profile.DisplayName + " (" + profile.Id + ")");
        }
        catch (Exception ex)
        {
            AppendLog("[WARN] 图标操作已成功，但管理档案保存失败 / Icon operation succeeded, but managed profile save failed: " + ex.Message);
        }
    }

    private static string ExtractBackupFolder(string output)
    {
        if (string.IsNullOrWhiteSpace(output)) return string.Empty;
        string[] lines = output.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            int marker = lines[i].IndexOf("Backup created:", StringComparison.OrdinalIgnoreCase);
            if (marker < 0) continue;
            string value = lines[i].Substring(marker + "Backup created:".Length).Trim();
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }
        return string.Empty;
    }

    private void InvokePrecheck()
    {
        RunWithUi("正在预检查... / Checking plan...", "预检查完成 / Plan ready", delegate
        {
            RequireAppPath();
            AutoDetectTarget(false);
            string text;
            bool storeDirectExe = storeMode && string.Equals(Path.GetExtension(GetAppPath()), ".exe", StringComparison.OrdinalIgnoreCase);
            if (storeDirectExe)
            {
                text = L(
                    "AppIconChanger Store 预检查\r\n============================\r\n[BLOCKED] 已识别程序 EXE，但 Store 版仅提供诊断，不修改或回滚 EXE 与运行时资产。请改选用户目录中的 .lnk 快捷方式。",
                    "AppIconChanger Store plan\r\n=========================\r\n[BLOCKED] The executable was identified, but the Store edition is diagnostics-only for EXEs and never patches or restores EXE/runtime assets. Select a user .lnk shortcut instead.");
            }
            else if (IsNativePwaTarget())
            {
                text = NativePwaService.Plan(GetAppPath(), GetImagePathOrEmpty());
            }
            else if (CanUseNativeExePath())
            {
                text = NativeExeIconService.Plan(GetAppPath(), GetImagePathOrEmpty(), patchRuntimeBox.Checked, GetExperimentalDepthValue());
            }
            else if (UseAdvanced())
            {
                throw new NativeUnsupportedTargetException(BuildUnsupportedEnhancedMessage());
            }
            else
            {
                text = GetBasicPlanText();
            }

            string resolvedExe = lastDetectionInfo == null ? string.Empty : lastDetectionInfo.ResolvedExe;
            text += "\r\n\r\nStore / distribution policy\r\n---------------------------\r\n" +
                NativeDistributionService.BuildPolicyReport(GetAppPath(), resolvedExe, storeDirectExe || UseAdvanced());

            AppendLog(text);
            MessageBox.Show(this, NativeLocalizationService.LocalizeDisplayText(TrimForDialog(text)), L("预检查结果", "Plan result"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
    }

    private void InvokeApply()
    {
        RunWithUi("正在应用所选方案... / Applying...", "图标已处理 / Icon processed", delegate
        {
            RequireAppPath();
            RequireImagePath();
            AutoDetectTarget(false);
            ValidateStoreApplyPolicy();
            if (UseAdvanced())
            {
                string confirmText = L(
                    "增强方案会修改 EXE 图标资源并先创建备份；如果输入的是 .lnk，还会同步更新这个快捷方式图标。\r\n\r\n如果目标程序正在运行，工具会先关闭它，未保存的数据可能丢失。继续？",
                    "Enhanced mode patches EXE icon resources after creating a backup. If the input is a .lnk, that shortcut icon will also be synchronized.\r\n\r\nIf the target app is running, it will be closed first and unsaved data may be lost. Continue?");
                bool signedExe = patchExeBox.Checked && lastDetectionInfo != null && NativeAuthenticodeService.IsSignedStatus(lastDetectionInfo.SignatureStatus);
                if (signedExe)
                {
                    string signedPlan = NativeExeIconService.Plan(GetAppPath(), GetImagePathOrEmpty(), patchRuntimeBox.Checked, GetExperimentalDepthValue());
                    AppendLog(signedPlan);
                    confirmText += "\r\n\r\n" + L("检测到嵌入式数字签名：", "Embedded signature detected:") +
                        "\r\n" + L("状态：", "Status: ") + EmptyToNone(lastDetectionInfo.SignatureStatus) +
                        "\r\n" + L("发布者：", "Signer: ") + EmptyToNone(lastDetectionInfo.SignerSubject) +
                        "\r\n" + L("修改 EXE 资源会使该签名失效；原始签名文件会保存在备份中。工具不能替第三方重新签名。", "Patching EXE resources will invalidate this signature. The original signed file is retained in the backup; this tool cannot re-sign third-party software.");
                }
                if (experimentalAssetsBox.Checked)
                {
                    confirmText += "\r\n\r\n" + L("已启用实验覆盖，扫描深度：", "Experimental coverage is enabled. Scan depth: ") + GetExperimentalDepthValue() + L("。请先确认预检查列出的目标文件。", ". Confirm the files listed in the plan first.");
                }
                if (experimentalStoreBox.Checked)
                {
                    confirmText += "\r\n\r\n" + L("已启用 MSIX/UWP 极高风险实验项。它可能因权限、包完整性或应用更新而失败或恢复原状。", "The high-risk MSIX/UWP option is enabled. It may fail or revert because of permissions, package integrity, or app updates.");
                }
                DialogResult answer = MessageBox.Show(this, confirmText, signedExe ? L("数字签名将失效", "Signature will be invalidated") : L("确认应用增强方案", "Confirm enhanced apply"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes)
                {
                    AppendLog("[INFO] 用户取消增强方案。 / User cancelled enhanced apply.");
                    return;
                }

                bool advancedElevated = false;
                if (!storeMode && !IsAdmin())
                {
                    DialogResult adminAnswer = MessageBox.Show(this, L("增强方案通常需要管理员权限。是否申请一次管理员权限并直接执行当前修复？", "Enhanced mode usually needs administrator permission. Request UAC once and continue?"), L("需要管理员权限", "Administrator permission required"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (adminAnswer != DialogResult.Yes)
                    {
                        AppendLog("[INFO] 用户取消管理员权限请求。 / User cancelled administrator permission request.");
                        return;
                    }
                    advancedElevated = true;
                }

                string output;
                if (CanUseNativeExePath())
                {
                    output = advancedElevated
                        ? RunElevatedNativeExeApply(GetAppPath(), GetImagePath(), runtime.IconStore, refreshCacheBox.Checked, patchRuntimeBox.Checked, GetExperimentalDepthValue())
                        : NativeExeIconService.Apply(GetAppPath(), GetImagePath(), runtime.IconStore, refreshCacheBox.Checked, patchRuntimeBox.Checked, GetExperimentalDepthValue()).Output;
                }
                else
                {
                    throw new NativeUnsupportedTargetException(BuildUnsupportedEnhancedMessage());
                }
                AppendLog(output);
                RecordCurrentManagedProfile(output);
                MessageBox.Show(this, L("图标处理完成。请重新启动目标应用；必要时取消固定后重新固定任务栏图标。", "Icon processing completed. Restart the target app; if needed, unpin and re-pin the taskbar icon."), NativeLocalizationService.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (Path.GetExtension(GetAppPath()).ToLowerInvariant() != ".lnk")
            {
                throw new InvalidOperationException("基础方案只支持 .lnk 快捷方式。要处理 EXE，请勾选“同步 EXE 图标资源”。 / Basic mode only supports .lnk shortcuts. To handle EXE icons, enable Sync EXE icon.");
            }

            List<string> args = new List<string>();
            args.Add(GetAppPath());
            args.Add(GetImagePath());
            args.Add("-NoDialogs");
            if (!refreshCacheBox.Checked)
            {
                args.Add("-NoRefresh");
            }

            bool basicElevated = false;
            if (!storeMode && !IsAdmin() && ShortcutLikelyNeedsAdmin(GetAppPath()))
            {
                DialogResult answer = MessageBox.Show(this, L("这个快捷方式位于公共桌面或系统开始菜单，通常需要管理员权限。是否申请一次管理员权限并直接应用图标？", "This shortcut is on the public desktop or system Start Menu and usually needs administrator permission. Request UAC once and apply?"), L("需要管理员权限", "Administrator permission required"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes)
                {
                    AppendLog("[INFO] 用户取消管理员权限请求。 / User cancelled administrator permission request.");
                    return;
                }
                basicElevated = true;
            }

            try
            {
                string output = ApplyBasicShortcut(args, basicElevated);
                AppendLog(output);
                RecordCurrentManagedProfile(output);
                ShowBasicApplySuccess();
            }
            catch (Exception ex)
            {
                if (!storeMode && !basicElevated && !IsAdmin() && LooksLikeAccessDenied(ex.Message))
                {
                    DialogResult answer = MessageBox.Show(this, L("保存快捷方式失败，可能需要管理员权限。是否申请一次管理员权限并直接重试？", "Saving the shortcut failed and may require administrator permission. Request UAC once and retry?"), L("需要管理员权限", "Administrator permission required"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (answer == DialogResult.Yes)
                    {
                        string output = ApplyBasicShortcut(args, true);
                        AppendLog(output);
                        RecordCurrentManagedProfile(output);
                        ShowBasicApplySuccess();
                        return;
                    }
                }
                throw;
            }
        });
    }

    private void ShowBasicApplySuccess()
    {
        string message = IsNativePwaTarget()
            ? L("PWA 图标源、二进制 MD5 和快捷方式已同步；Chrome/Edge 宿主 EXE 未修改。", "PWA icon source, binary MD5, and shortcuts synchronized; the Chrome/Edge host EXE was not modified.")
            : L("快捷方式图标处理完成。", "Shortcut icon processed.");
        MessageBox.Show(this, message, NativeLocalizationService.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private string ApplyBasicShortcut(List<string> compatibilityArgs, bool elevated)
    {
        string shortcutPath = GetAppPath();
        string pwaBackupRoot = ResolveChromePwaBackupRoot(shortcutPath);
        if (!string.IsNullOrWhiteSpace(pwaBackupRoot))
        {
            AppendLog("[INFO] Chrome/Edge PWA uses Native Core to synchronize its source icon, binary MD5 and shortcuts.");
            if (!elevated)
            {
                return NativePwaService.Apply(shortcutPath, GetImagePath(), runtime.IconStore, refreshCacheBox.Checked).Output;
            }
            return RunElevatedNativePwaApply(shortcutPath, GetImagePath(), runtime.IconStore, refreshCacheBox.Checked);
        }

        if (!elevated)
        {
            NativeShortcutApplyResult result = NativeShortcutService.Apply(
                shortcutPath,
                GetImagePath(),
                runtime.IconStore,
                refreshCacheBox.Checked,
                GetNativeShortcutBackupRoot(shortcutPath),
                lastDetectionInfo == null ? "standard-lnk" : lastDetectionInfo.AppKind,
                lastDetectionInfo == null ? "safe" : lastDetectionInfo.RiskLevel);
            return result.Output;
        }

        return RunElevatedNativeShortcutApply(
            shortcutPath,
            GetImagePath(),
            runtime.IconStore,
            refreshCacheBox.Checked,
            GetNativeShortcutBackupRoot(shortcutPath),
            lastDetectionInfo == null ? "standard-lnk" : lastDetectionInfo.AppKind,
            lastDetectionInfo == null ? "safe" : lastDetectionInfo.RiskLevel);
    }

    private bool CanUseNativeExePath()
    {
        if (!patchExeBox.Checked || experimentalStoreBox.Checked)
        {
            return false;
        }
        if (lastDetectionInfo == null)
        {
            return false;
        }
        return !string.Equals(lastDetectionInfo.AppKind, "chrome-pwa", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(lastDetectionInfo.AppKind, "edge-pwa", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(lastDetectionInfo.AppKind, "system-launcher", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(lastDetectionInfo.AppKind, "wsl-ollama", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(lastDetectionInfo.AppKind, "broken-lnk", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(lastDetectionInfo.AppKind, "protected-system-exe", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(lastDetectionInfo.AppKind, "msix-uwp", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsNativePwaTarget()
    {
        return lastDetectionInfo != null &&
            (string.Equals(lastDetectionInfo.AppKind, "chrome-pwa", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(lastDetectionInfo.AppKind, "edge-pwa", StringComparison.OrdinalIgnoreCase));
    }

    private string BuildUnsupportedEnhancedMessage()
    {
        if (lastDetectionInfo == null || string.IsNullOrWhiteSpace(lastDetectionInfo.AppKind))
        {
            return "原生核心无法安全识别该目标，增强操作已停止。 / Native Core could not safely classify this target; enhanced operation stopped.";
        }

        string kind = lastDetectionInfo.AppKind;
        if (string.Equals(kind, "msix-uwp", StringComparison.OrdinalIgnoreCase))
        {
            return "该目标识别为 MSIX/UWP。当前只提供诊断，不修改包资产，也不会启动 PowerShell 兼容后端。 / This target is MSIX/UWP. It is diagnostics-only; package assets will not be modified and no PowerShell compatibility backend will be started.";
        }
        if (string.Equals(kind, "protected-system-exe", StringComparison.OrdinalIgnoreCase))
        {
            return "该目标是受保护的 Windows 系统 EXE，禁止修改其资源。 / This target is a protected Windows system EXE; resource modification is blocked.";
        }
        if (string.Equals(kind, "broken-lnk", StringComparison.OrdinalIgnoreCase))
        {
            return "该快捷方式记录的目标 EXE 不存在。请先修复或重新创建快捷方式，再执行图标修改。预检查中的证据可能列出唯一的迁移候选，但工具不会自动改写目标。 / The shortcut target EXE is missing. Repair or recreate the shortcut before changing its icon. Precheck evidence may list a unique relocated candidate, but the tool will not rewrite the target automatically.";
        }
        if (string.Equals(kind, "system-launcher", StringComparison.OrdinalIgnoreCase) || string.Equals(kind, "wsl-ollama", StringComparison.OrdinalIgnoreCase))
        {
            return "该快捷方式使用共享系统启动器，只允许修改快捷方式图标，禁止修改系统宿主 EXE。 / This shortcut uses a shared system launcher. Only the shortcut icon may be changed; the system host EXE is blocked.";
        }
        if (string.Equals(kind, "chrome-pwa", StringComparison.OrdinalIgnoreCase) || string.Equals(kind, "edge-pwa", StringComparison.OrdinalIgnoreCase))
        {
            return "浏览器 PWA 应修改独立图标源和快捷方式，不能修改浏览器宿主 EXE。 / Browser PWAs must update their icon source and shortcut; the browser host EXE must not be patched.";
        }
        return "当前目标类型不支持原生 EXE 增强操作 / Native EXE enhancement is not supported for this target type: " + kind + ".";
    }

    private string GetNativeShortcutBackupRoot(string shortcutPath)
    {
        if (lastDetectionInfo != null && !string.IsNullOrWhiteSpace(lastDetectionInfo.BackupRoot))
        {
            return lastDetectionInfo.BackupRoot;
        }
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(local, "AppIconChanger", "Backups", "Shortcuts", Path.GetFileNameWithoutExtension(shortcutPath));
    }

    private string[] EnsureLegacySystemLauncherBackupsMigrated()
    {
        string appPath = GetAppPath();
        if (lastDetectionInfo == null ||
            !string.Equals(lastDetectionInfo.ExecutionKind, "system-launcher", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetExtension(appPath), ".lnk", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(lastDetectionInfo.ResolvedExe))
        {
            return new string[0];
        }

        string exeDirectory = Path.GetDirectoryName(lastDetectionInfo.ResolvedExe);
        if (string.IsNullOrWhiteSpace(exeDirectory)) return new string[0];
        string legacyRoot = Path.Combine(exeDirectory, "AppIconChanger_Backups");
        string[] migrated = NativeShortcutService.MigrateLegacySystemLauncherBackups(
            appPath,
            lastDetectionInfo.ResolvedExe,
            legacyRoot,
            GetNativeShortcutBackupRoot(appPath));
        if (migrated.Length > 0)
        {
            AppendLog("[INFO] 已识别旧版系统启动器备份并转换为安全的 shortcut-only 备份 / Legacy system-launcher backups are available as safe shortcut-only backups: " + migrated.Length.ToString());
        }
        return migrated;
    }

    private static string MapLegacyBackupSelection(string selectedBackupPath, string[] migratedFolders)
    {
        if (string.IsNullOrWhiteSpace(selectedBackupPath) || migratedFolders == null) return selectedBackupPath;
        string selectedFull;
        try { selectedFull = Path.GetFullPath(selectedBackupPath).TrimEnd(Path.DirectorySeparatorChar); }
        catch { return selectedBackupPath; }
        foreach (string folder in migratedFolders)
        {
            string infoPath = Path.Combine(folder, "backup-info.txt");
            if (!File.Exists(infoPath)) continue;
            foreach (string line in File.ReadAllLines(infoPath, Encoding.UTF8))
            {
                if (!line.StartsWith("Migrated from legacy folder:", StringComparison.OrdinalIgnoreCase)) continue;
                string source = line.Substring("Migrated from legacy folder:".Length).Trim();
                try
                {
                    if (string.Equals(Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar), selectedFull, StringComparison.OrdinalIgnoreCase))
                    {
                        return folder;
                    }
                }
                catch
                {
                }
            }
        }
        return selectedBackupPath;
    }

    private static string RunElevatedNativeShortcutApply(string shortcutPath, string imagePath, string iconStore, bool refreshCache, string backupRoot, string appKind, string riskLevel)
    {
        NativeDistributionService.EnsureElevationAllowed();
        string resultPath = Path.Combine(Path.GetTempPath(), "AppIconChanger-NativeResult-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            StringBuilder arguments = new StringBuilder();
            arguments.Append("--native-shortcut-apply --shortcut ");
            arguments.Append(RuntimeContext.QuoteArg(shortcutPath));
            arguments.Append(" --image ");
            arguments.Append(RuntimeContext.QuoteArg(imagePath));
            arguments.Append(" --icon-store ");
            arguments.Append(RuntimeContext.QuoteArg(iconStore));
            arguments.Append(" --result ");
            arguments.Append(RuntimeContext.QuoteArg(resultPath));
            arguments.Append(" --backup-root ");
            arguments.Append(RuntimeContext.QuoteArg(backupRoot));
            arguments.Append(" --app-kind ");
            arguments.Append(RuntimeContext.QuoteArg(appKind));
            arguments.Append(" --risk-level ");
            arguments.Append(RuntimeContext.QuoteArg(riskLevel));
            if (!refreshCache)
            {
                arguments.Append(" --no-refresh");
            }

            ProcessStartInfo startInfo = new ProcessStartInfo();
            startInfo.FileName = Application.ExecutablePath;
            startInfo.Arguments = arguments.ToString();
            startInfo.UseShellExecute = true;
            startInfo.Verb = "runas";
            startInfo.WindowStyle = ProcessWindowStyle.Hidden;
            try
            {
                using (Process process = Process.Start(startInfo))
                {
                    if (process == null)
                    {
                        throw new InvalidOperationException("Unable to start elevated Native Core helper.");
                    }
                    process.WaitForExit();
                    string output = File.Exists(resultPath) ? File.ReadAllText(resultPath, Encoding.UTF8) : string.Empty;
                    if (process.ExitCode != 0)
                    {
                        throw new InvalidOperationException(string.IsNullOrWhiteSpace(output) ? "Elevated Native Core command failed." : output);
                    }
                    return output;
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("用户取消了管理员权限请求，或原生提权执行失败。 / UAC was cancelled or the native elevated command failed. " + ex.Message, ex);
            }
        }
        finally
        {
            try
            {
                if (File.Exists(resultPath))
                {
                    File.Delete(resultPath);
                }
            }
            catch
            {
            }
        }
    }

    private static string RunElevatedNativeShortcutRestore(string shortcutPath, string backupRoot, string backupFolder, bool refreshCache)
    {
        NativeDistributionService.EnsureElevationAllowed();
        string resultPath = Path.Combine(Path.GetTempPath(), "AppIconChanger-NativeRestoreResult-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            StringBuilder arguments = new StringBuilder();
            arguments.Append("--native-shortcut-restore --shortcut ");
            arguments.Append(RuntimeContext.QuoteArg(shortcutPath));
            arguments.Append(" --backup-root ");
            arguments.Append(RuntimeContext.QuoteArg(backupRoot));
            arguments.Append(" --result ");
            arguments.Append(RuntimeContext.QuoteArg(resultPath));
            if (!string.IsNullOrWhiteSpace(backupFolder))
            {
                arguments.Append(" --backup-folder ");
                arguments.Append(RuntimeContext.QuoteArg(backupFolder));
            }
            if (!refreshCache)
            {
                arguments.Append(" --no-refresh");
            }

            ProcessStartInfo startInfo = new ProcessStartInfo();
            startInfo.FileName = Application.ExecutablePath;
            startInfo.Arguments = arguments.ToString();
            startInfo.UseShellExecute = true;
            startInfo.Verb = "runas";
            startInfo.WindowStyle = ProcessWindowStyle.Hidden;
            try
            {
                using (Process process = Process.Start(startInfo))
                {
                    if (process == null)
                    {
                        throw new InvalidOperationException("Unable to start elevated Native Core restore helper.");
                    }
                    process.WaitForExit();
                    string output = File.Exists(resultPath) ? File.ReadAllText(resultPath, Encoding.UTF8) : string.Empty;
                    if (process.ExitCode != 0)
                    {
                        throw new InvalidOperationException(string.IsNullOrWhiteSpace(output) ? "Elevated Native Core restore failed." : output);
                    }
                    return output;
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("用户取消了管理员权限请求，或原生快捷方式回滚失败。 / UAC was cancelled or native shortcut restore failed. " + ex.Message, ex);
            }
        }
        finally
        {
            try
            {
                if (File.Exists(resultPath))
                {
                    File.Delete(resultPath);
                }
            }
            catch
            {
            }
        }
    }

    private static string RunElevatedNativePwaApply(string shortcutPath, string imagePath, string iconStore, bool refreshCache)
    {
        string resultPath = Path.Combine(Path.GetTempPath(), "AppIconChanger-NativePwaResult-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            StringBuilder arguments = new StringBuilder();
            arguments.Append("--native-pwa-apply --shortcut ");
            arguments.Append(RuntimeContext.QuoteArg(shortcutPath));
            arguments.Append(" --image ");
            arguments.Append(RuntimeContext.QuoteArg(imagePath));
            arguments.Append(" --icon-store ");
            arguments.Append(RuntimeContext.QuoteArg(iconStore));
            arguments.Append(" --result ");
            arguments.Append(RuntimeContext.QuoteArg(resultPath));
            if (!refreshCache)
            {
                arguments.Append(" --no-refresh");
            }
            return RunElevatedNativeSelf(arguments.ToString(), resultPath, "PWA apply");
        }
        finally
        {
            TryDeleteResultFile(resultPath);
        }
    }

    private static string RunElevatedNativePwaRestore(string shortcutPath, string backupFolder, bool refreshCache)
    {
        string resultPath = Path.Combine(Path.GetTempPath(), "AppIconChanger-NativePwaRestoreResult-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            StringBuilder arguments = new StringBuilder();
            arguments.Append("--native-pwa-restore --shortcut ");
            arguments.Append(RuntimeContext.QuoteArg(shortcutPath));
            arguments.Append(" --result ");
            arguments.Append(RuntimeContext.QuoteArg(resultPath));
            if (!string.IsNullOrWhiteSpace(backupFolder))
            {
                arguments.Append(" --backup-folder ");
                arguments.Append(RuntimeContext.QuoteArg(backupFolder));
            }
            if (!refreshCache)
            {
                arguments.Append(" --no-refresh");
            }
            return RunElevatedNativeSelf(arguments.ToString(), resultPath, "PWA restore");
        }
        finally
        {
            TryDeleteResultFile(resultPath);
        }
    }

    private static string RunElevatedNativeExeApply(string inputPath, string imagePath, string iconStore, bool refreshCache, bool patchRuntimeAssets, string scanDepth)
    {
        string resultPath = Path.Combine(Path.GetTempPath(), "AppIconChanger-NativeExeResult-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            StringBuilder arguments = new StringBuilder();
            arguments.Append("--native-exe-apply --input ");
            arguments.Append(RuntimeContext.QuoteArg(inputPath));
            arguments.Append(" --image ");
            arguments.Append(RuntimeContext.QuoteArg(imagePath));
            arguments.Append(" --icon-store ");
            arguments.Append(RuntimeContext.QuoteArg(iconStore));
            arguments.Append(" --result ");
            arguments.Append(RuntimeContext.QuoteArg(resultPath));
            if (patchRuntimeAssets) arguments.Append(" --patch-runtime");
            arguments.Append(" --scan-depth ");
            arguments.Append(RuntimeContext.QuoteArg(scanDepth));
            if (!refreshCache) arguments.Append(" --no-refresh");
            return RunElevatedNativeSelf(arguments.ToString(), resultPath, "EXE apply");
        }
        finally
        {
            TryDeleteResultFile(resultPath);
        }
    }

    private static string RunElevatedNativeExeRestore(string inputPath, string backupFolder, bool refreshCache)
    {
        string resultPath = Path.Combine(Path.GetTempPath(), "AppIconChanger-NativeExeRestoreResult-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            StringBuilder arguments = new StringBuilder();
            arguments.Append("--native-exe-restore --input ");
            arguments.Append(RuntimeContext.QuoteArg(inputPath));
            arguments.Append(" --result ");
            arguments.Append(RuntimeContext.QuoteArg(resultPath));
            if (!string.IsNullOrWhiteSpace(backupFolder))
            {
                arguments.Append(" --backup-folder ");
                arguments.Append(RuntimeContext.QuoteArg(backupFolder));
            }
            if (!refreshCache) arguments.Append(" --no-refresh");
            return RunElevatedNativeSelf(arguments.ToString(), resultPath, "EXE restore");
        }
        finally
        {
            TryDeleteResultFile(resultPath);
        }
    }

    private static string RunElevatedNativeManagedReapply(string profileId)
    {
        string resultPath = Path.Combine(Path.GetTempPath(), "AppIconChanger-NativeManagedReapply-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            StringBuilder arguments = new StringBuilder();
            arguments.Append("--native-managed-reapply --profile-id ");
            arguments.Append(RuntimeContext.QuoteArg(profileId));
            arguments.Append(" --result ");
            arguments.Append(RuntimeContext.QuoteArg(resultPath));
            return RunElevatedNativeSelf(arguments.ToString(), resultPath, "managed-app reapply");
        }
        finally
        {
            TryDeleteResultFile(resultPath);
        }
    }

    private static string RunElevatedNativeSelf(string arguments, string resultPath, string operation)
    {
        NativeDistributionService.EnsureElevationAllowed();
        ProcessStartInfo startInfo = new ProcessStartInfo();
        startInfo.FileName = Application.ExecutablePath;
        startInfo.Arguments = arguments;
        startInfo.UseShellExecute = true;
        startInfo.Verb = "runas";
        startInfo.WindowStyle = ProcessWindowStyle.Hidden;
        try
        {
            using (Process process = Process.Start(startInfo))
            {
                if (process == null)
                {
                    throw new InvalidOperationException("Unable to start elevated Native Core helper.");
                }
                process.WaitForExit();
                string output = File.Exists(resultPath) ? File.ReadAllText(resultPath, Encoding.UTF8) : string.Empty;
                if (process.ExitCode != 0)
                {
                    throw new InvalidOperationException(string.IsNullOrWhiteSpace(output) ? "Elevated Native Core " + operation + " failed." : output);
                }
                return output;
            }
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("用户取消了管理员权限请求，或原生 " + operation + " 失败。 / UAC was cancelled or native " + operation + " failed. " + ex.Message, ex);
        }
    }

    private static void TryDeleteResultFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }

    private static bool IsShortcutOnlyBackupFolder(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return false;
        }
        string infoPath = Path.Combine(folder, "backup-info.txt");
        if (!File.Exists(infoPath))
        {
            return false;
        }
        try
        {
            foreach (string line in File.ReadAllLines(infoPath, Encoding.UTF8))
            {
                if (line.StartsWith("Backup type:", StringComparison.OrdinalIgnoreCase) &&
                    line.Substring("Backup type:".Length).Trim().Equals("shortcut-only", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch
        {
        }
        return false;
    }

    private static bool IsPwaBackupFolder(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return false;
        }
        string infoPath = Path.Combine(folder, "backup-info.txt");
        if (!File.Exists(infoPath))
        {
            return false;
        }
        try
        {
            foreach (string line in File.ReadAllLines(infoPath, Encoding.UTF8))
            {
                if (line.StartsWith("Backup type:", StringComparison.OrdinalIgnoreCase) &&
                    line.Substring("Backup type:".Length).Trim().Equals("pwa", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch
        {
        }
        return false;
    }

    private static bool IsExeBackupFolder(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return false;
        string infoPath = Path.Combine(folder, "backup-info.txt");
        if (!File.Exists(infoPath)) return false;
        try
        {
            string text = File.ReadAllText(infoPath, Encoding.UTF8);
            return text.IndexOf("Backup type: pwa", StringComparison.OrdinalIgnoreCase) < 0 &&
                (text.IndexOf("Backup type: exe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 (text.IndexOf("Resolved EXE:", StringComparison.OrdinalIgnoreCase) >= 0 && text.IndexOf("Backup file:", StringComparison.OrdinalIgnoreCase) >= 0));
        }
        catch
        {
            return false;
        }
    }

    private void InvokeDiagnostics()
    {
        RunWithUi("正在导出诊断信息... / Exporting diagnostics...", "诊断信息已导出 / Diagnostics exported", delegate
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrWhiteSpace(desktop))
            {
                desktop = runtime.TempRoot;
            }
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string outputPath = Path.Combine(desktop, "AppIconChanger-Diagnostics-" + stamp + ".txt");
            string output = NativeDiagnosticsService.ExportDiagnostics(GetAppPathOrEmpty(), GetImagePathOrEmpty(), BuildFullLogText(), outputPath, GetExperimentalDepthValue());
            AppendLog("[INFO] 诊断信息已导出 / Diagnostics exported: " + output);
            Process.Start("explorer.exe", "/select," + RuntimeContext.QuoteArg(outputPath));
            MessageBox.Show(this, L("诊断信息已导出:\r\n", "Diagnostics exported:\r\n") + outputPath, NativeLocalizationService.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
    }

    private void InvokeIssuePackage()
    {
        RunWithUi("正在导出问题包... / Exporting issue package...", "问题包已导出 / Issue package exported", delegate
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrWhiteSpace(desktop))
            {
                desktop = runtime.TempRoot;
            }
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string outputPath = Path.Combine(desktop, "AppIconChanger-IssuePackage-" + stamp + ".zip");
            string output = NativeDiagnosticsService.ExportIssuePackage(GetAppPathOrEmpty(), GetImagePathOrEmpty(), BuildFullLogText(), outputPath, GetExperimentalDepthValue());
            FileInfo issueFile = new FileInfo(output);
            string issueHash = NativeDiagnosticsService.ComputeFileSha256(output);
            AppendLog("[OK] 问题包已导出并验证 / Issue package exported and verified: " + output);
            AppendLog("[INFO] Issue package bytes: " + issueFile.Length.ToString() + "; SHA256: " + issueHash);
            Process.Start("explorer.exe", "/select," + RuntimeContext.QuoteArg(outputPath));
            MessageBox.Show(this,
                L("问题包已导出并通过完整性检查:\r\n", "Issue package exported and verified:\r\n") + outputPath +
                "\r\n\r\nBytes: " + issueFile.Length.ToString() + "\r\nSHA256: " + issueHash +
                L("\r\n\r\n问题包不会包含用户图片、EXE 或快捷方式文件本体。", "\r\n\r\nThe package does not copy your image, EXE or shortcut file."),
                NativeLocalizationService.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
    }

    private void InvokeRegressionCase()
    {
        string issuePackagePath;
        using (OpenFileDialog dialog = new OpenFileDialog())
        {
            dialog.Title = L("选择原生问题包", "Select native issue package");
            dialog.Filter = L("AppIconChanger 问题包 (*.zip)|*.zip|所有文件 (*.*)|*.*", "AppIconChanger issue package (*.zip)|*.zip|All files (*.*)|*.*");
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            issuePackagePath = dialog.FileName;
        }

        string outputRoot;
        using (FolderBrowserDialog dialog = new FolderBrowserDialog())
        {
            dialog.Description = L("选择回归用例保存目录", "Select regression fixture output folder");
            dialog.SelectedPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            outputRoot = dialog.SelectedPath;
        }

        RunWithUi("正在生成脱敏回归用例... / Creating sanitized regression fixture...", "回归用例已生成 / Regression fixture created", delegate
        {
            string casePath = NativeIssueWorkflowService.CreateRegressionCaseFromIssuePackage(issuePackagePath, outputRoot);
            NativeRegressionReplaySummary replay = NativeIssueWorkflowService.ReplayRegressionCases(casePath);
            if (replay.Total != 1 || replay.Passed != 1 || replay.Failed != 0)
                throw new InvalidOperationException("Generated regression fixture did not pass native replay validation.");
            AppendLog("[INFO] 回归用例已生成 / Regression fixture created: " + casePath);
            AppendLog("[OK] 原生回归重放通过 / Native regression replay passed: 1/1");
            Process.Start("explorer.exe", "/select," + RuntimeContext.QuoteArg(casePath));
            MessageBox.Show(this,
                L("回归用例已生成:\r\n", "Regression fixture created:\r\n") + casePath +
                L("\r\n\r\n原生重放校验：通过 1/1。", "\r\n\r\nNative replay validation: passed 1/1.") +
                L("\r\n\r\n用例不包含用户图片、EXE、快捷方式、原始路径或诊断日志。", "\r\n\r\nThe fixture contains no user image, EXE, shortcut, raw path, or diagnostics log."),
                NativeLocalizationService.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
    }

    private void InvokeFieldEvidence()
    {
        RunWithUi("正在导出现场验收报告... / Exporting field evidence...", "现场验收报告已导出 / Field evidence exported", delegate
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrWhiteSpace(desktop)) desktop = runtime.TempRoot;
            string outputPath = Path.Combine(desktop, "AppIconChanger-FieldEvidence-" + NativeFieldEvidenceService.GetDeviceId() + ".json");
            string reportPath = NativeFieldEvidenceService.Export(GetAppPathOrEmpty(), outputPath, GetExperimentalDepthValue());
            AppendLog("[INFO] 现场验收报告已导出 / Field evidence exported: " + reportPath);
            Process.Start("explorer.exe", "/select," + RuntimeContext.QuoteArg(reportPath));
            MessageBox.Show(this,
                L("现场验收报告已导出:\r\n", "Field evidence exported:\r\n") + reportPath +
                L("\r\n\r\n同时生成同名 Markdown。报告默认不记录完整目标路径。", "\r\n\r\nA matching Markdown file was created. Raw target paths are omitted by default."),
                NativeLocalizationService.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
    }

    private void InvokeAttachFieldEvidence()
    {
        string evidencePath;
        using (OpenFileDialog dialog = new OpenFileDialog())
        {
            dialog.Title = L("选择现场证据 JSON", "Select field evidence JSON");
            dialog.Filter = L("现场证据 JSON (*.json)|*.json|所有文件 (*.*)|*.*", "Field evidence JSON (*.json)|*.json|All files (*.*)|*.*");
            dialog.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            evidencePath = dialog.FileName;
        }

        FieldEvidenceAttachRequest request;
        if (!TryPromptFieldEvidenceAttachment(evidencePath, out request))
        {
            return;
        }

        RunWithUi("正在附加现场证据... / Attaching field evidence...", "现场证据已附加 / Field evidence attached", delegate
        {
            string attachedPath = NativeFieldEvidenceService.AttachEvidence(request.EvidencePath, request.Section, request.ItemId, request.ArtifactOrUrl, string.Empty);
            string reason;
            bool ready = NativeFieldEvidenceService.TryValidateReleaseEvidence(attachedPath, out reason);
            AppendLog("[INFO] 现场证据已附加 / Field evidence attached: " + request.Section + " / " + request.ItemId);
            AppendLog("[INFO] 已写回现场证据 JSON / Updated field evidence JSON: " + attachedPath);
            AppendLog(ready
                ? "[OK] 发布现场证据已满足 / Release field evidence is ready."
                : "[WARN] 发布现场证据仍未补齐 / Release field evidence is still incomplete: " + reason);
            Process.Start("explorer.exe", "/select," + RuntimeContext.QuoteArg(attachedPath));

            StringBuilder message = new StringBuilder();
            message.AppendLine(L("现场证据已附加:", "Field evidence attached:"));
            message.AppendLine(attachedPath);
            message.AppendLine();
            message.AppendLine(L("证据项: ", "Evidence item: ") + request.Section + " / " + request.ItemId);
            message.AppendLine(L("本地文件会写入 SHA256 摘要；HTTPS 会写入 URL 引用。", "Local files are stored as SHA256 references; HTTPS values are stored as URL references."));
            message.AppendLine();
            if (ready)
            {
                message.AppendLine(L("结果: 已满足发布现场证据门禁。", "Result: The release field evidence gate is satisfied."));
            }
            else
            {
                message.AppendLine(L("结果: 仍缺少现场证据。", "Result: Field evidence is still incomplete."));
                message.AppendLine();
                message.AppendLine(L("缺口:", "Missing evidence:"));
                message.AppendLine(reason);
            }
            MessageBox.Show(this, TrimForDialog(message.ToString()), L("附加现场证据", "Attach field evidence"), MessageBoxButtons.OK, ready ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        });
    }

    private bool TryPromptFieldEvidenceAttachment(string evidencePath, out FieldEvidenceAttachRequest request)
    {
        request = null;
        FieldEvidenceAttachRequest selectedRequest = null;
        using (DpiAwareDialogForm dialog = new DpiAwareDialogForm())
        {
            dialog.Text = L("附加现场证据", "Attach field evidence");
            dialog.StartPosition = FormStartPosition.CenterParent;
            dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
            dialog.MaximizeBox = false;
            dialog.MinimizeBox = false;
            dialog.ClientSize = new Size(650, 420);
            dialog.MinimumSize = new Size(560, 380);
            dialog.Font = NewBodyFont(9.5F, FontStyle.Regular);
            dialog.BackColor = Color.FromArgb(255, 245, 250);
            dialog.ForeColor = Color.FromArgb(54, 42, 62);

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 3;
            root.RowCount = 7;
            root.Padding = new Padding(18);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120F));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            dialog.Controls.Add(root);

            Label intro = NewHintLabel("把截图、诊断文本、问题包或 HTTPS 链接附加到某个现场验收项。不会把本机完整路径写进证据。 / Attach a screenshot, diagnostics file, issue package, or HTTPS URL to one field-evidence item. Raw local paths are not stored.");
            intro.MaximumSize = new Size(596, 0);
            intro.Margin = new Padding(0, 0, 0, 14);
            root.Controls.Add(intro, 0, 0);
            root.SetColumnSpan(intro, 3);

            Label evidenceLabel = NewHintLabel("证据文件 / Evidence JSON");
            evidenceLabel.Margin = new Padding(0, 5, 12, 8);
            root.Controls.Add(evidenceLabel, 0, 1);
            TextBox evidenceBox = NewTextBox();
            evidenceBox.ReadOnly = true;
            evidenceBox.Text = evidencePath;
            Control evidenceHost = NewTextBoxHost(evidenceBox);
            evidenceHost.Margin = new Padding(0, 0, 0, 10);
            root.Controls.Add(evidenceHost, 1, 1);
            root.SetColumnSpan(evidenceHost, 2);

            Label sectionLabel = NewHintLabel("矩阵 / Matrix");
            sectionLabel.Margin = new Padding(0, 7, 12, 8);
            root.Controls.Add(sectionLabel, 0, 2);
            ComboBox sectionBox = NewFieldEvidenceComboBox();
            sectionBox.Items.Add(new FieldEvidenceChoice("os", L("操作系统", "OS")));
            sectionBox.Items.Add(new FieldEvidenceChoice("app", L("应用类型", "Application")));
            sectionBox.Items.Add(new FieldEvidenceChoice("dpi", L("DPI 缩放", "DPI scale")));
            sectionBox.Items.Add(new FieldEvidenceChoice("privilege", L("权限", "Privilege")));
            sectionBox.Items.Add(new FieldEvidenceChoice("security", L("安全提示", "Security prompt")));
            root.Controls.Add(sectionBox, 1, 2);
            root.SetColumnSpan(sectionBox, 2);

            Label itemLabel = NewHintLabel("项目 / Item");
            itemLabel.Margin = new Padding(0, 7, 12, 8);
            root.Controls.Add(itemLabel, 0, 3);
            ComboBox itemBox = NewFieldEvidenceComboBox();
            root.Controls.Add(itemBox, 1, 3);
            root.SetColumnSpan(itemBox, 2);

            Label artifactLabel = NewHintLabel("证据 / Artifact");
            artifactLabel.Margin = new Padding(0, 7, 12, 8);
            root.Controls.Add(artifactLabel, 0, 4);
            TextBox artifactBox = NewTextBox();
            Control artifactHost = NewTextBoxHost(artifactBox);
            artifactHost.Margin = new Padding(0, 0, 10, 10);
            root.Controls.Add(artifactHost, 1, 4);
            Button browseButton = NewButton("浏览", 96, false);
            browseButton.Margin = new Padding(0, 0, 0, 10);
            browseButton.Click += delegate
            {
                using (OpenFileDialog artifactDialog = new OpenFileDialog())
                {
                    artifactDialog.Title = L("选择证据文件", "Select evidence artifact");
                    artifactDialog.Filter = L("证据文件 (*.png;*.jpg;*.jpeg;*.txt;*.json;*.zip)|*.png;*.jpg;*.jpeg;*.txt;*.json;*.zip|所有文件 (*.*)|*.*", "Evidence files (*.png;*.jpg;*.jpeg;*.txt;*.json;*.zip)|*.png;*.jpg;*.jpeg;*.txt;*.json;*.zip|All files (*.*)|*.*");
                    artifactDialog.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                    if (artifactDialog.ShowDialog(dialog) == DialogResult.OK)
                    {
                        artifactBox.Text = artifactDialog.FileName;
                    }
                }
            };
            root.Controls.Add(browseButton, 2, 4);

            Label hint = NewHintLabel("也可以直接粘贴 https:// 链接。发布门禁接受 screenshot-sha256 / diagnostics-sha256 / issuepackage-sha256 / selftest-sha256 或 HTTPS。 / You may paste an https:// URL. The release gate accepts SHA256 evidence references or HTTPS URLs.");
            hint.MaximumSize = new Size(596, 0);
            root.Controls.Add(hint, 0, 5);
            root.SetColumnSpan(hint, 3);

            FlowLayoutPanel buttonRow = NewFlowPanel();
            buttonRow.FlowDirection = FlowDirection.RightToLeft;
            buttonRow.Dock = DockStyle.Fill;
            Button okButton = NewButton("附加", 110, true);
            Button cancelButton = NewButton("取消", 110, false);
            cancelButton.Click += delegate { dialog.DialogResult = DialogResult.Cancel; };
            okButton.Click += delegate
            {
                FieldEvidenceChoice section = SelectedFieldEvidenceChoice(sectionBox);
                FieldEvidenceChoice item = SelectedFieldEvidenceChoice(itemBox);
                string artifact = artifactBox.Text.Trim();
                if (section == null || item == null || string.IsNullOrWhiteSpace(artifact))
                {
                    MessageBox.Show(dialog, L("请选择矩阵、项目和证据文件或 HTTPS 链接。", "Please select a matrix, item, and evidence file or HTTPS URL."), L("附加现场证据", "Attach field evidence"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                selectedRequest = new FieldEvidenceAttachRequest();
                selectedRequest.EvidencePath = evidencePath;
                selectedRequest.Section = section.Value;
                selectedRequest.ItemId = item.Value;
                selectedRequest.ArtifactOrUrl = artifact;
                dialog.DialogResult = DialogResult.OK;
            };
            buttonRow.Controls.Add(okButton);
            buttonRow.Controls.Add(cancelButton);
            root.Controls.Add(buttonRow, 0, 6);
            root.SetColumnSpan(buttonRow, 3);

            sectionBox.SelectedIndexChanged += delegate { PopulateFieldEvidenceItems(sectionBox, itemBox); };
            sectionBox.SelectedIndex = 0;
            dialog.AcceptButton = okButton;
            dialog.CancelButton = cancelButton;

            bool accepted = dialog.ShowDialog(this) == DialogResult.OK && selectedRequest != null;
            request = selectedRequest;
            return accepted;
        }
    }

    private static ComboBox NewFieldEvidenceComboBox()
    {
        ComboBox box = new ComboBox();
        box.DropDownStyle = ComboBoxStyle.DropDownList;
        box.Dock = DockStyle.Fill;
        box.Margin = new Padding(0, 0, 0, 10);
        box.Font = NewBodyFont(9.5F, FontStyle.Regular);
        return box;
    }

    private static FieldEvidenceChoice SelectedFieldEvidenceChoice(ComboBox box)
    {
        return box == null ? null : box.SelectedItem as FieldEvidenceChoice;
    }

    private static void PopulateFieldEvidenceItems(ComboBox sectionBox, ComboBox itemBox)
    {
        itemBox.Items.Clear();
        FieldEvidenceChoice section = SelectedFieldEvidenceChoice(sectionBox);
        string value = section == null ? string.Empty : section.Value;
        if (value == "os")
        {
            itemBox.Items.Add(new FieldEvidenceChoice("windows-10", "Windows 10"));
            itemBox.Items.Add(new FieldEvidenceChoice("windows-11", "Windows 11"));
        }
        else if (value == "app")
        {
            itemBox.Items.Add(new FieldEvidenceChoice("standard-software", NativeLocalizationService.Text("普通软件", "Standard software")));
            itemBox.Items.Add(new FieldEvidenceChoice("flutter", NativeLocalizationService.Text("Flutter 应用", "Flutter application")));
            itemBox.Items.Add(new FieldEvidenceChoice("electron-squirrel", "Electron 或 Squirrel"));
            itemBox.Items.Add(new FieldEvidenceChoice("browser-pwa", "Chrome 或 Edge PWA"));
            itemBox.Items.Add(new FieldEvidenceChoice("wsl-system-launcher", NativeLocalizationService.Text("WSL 或系统启动器", "WSL or system launcher")));
            itemBox.Items.Add(new FieldEvidenceChoice("program-files", NativeLocalizationService.Text("Program Files 软件", "Program Files application")));
        }
        else if (value == "dpi")
        {
            itemBox.Items.Add(new FieldEvidenceChoice("100", "100%"));
            itemBox.Items.Add(new FieldEvidenceChoice("125", "125%"));
            itemBox.Items.Add(new FieldEvidenceChoice("150", "150%"));
            itemBox.Items.Add(new FieldEvidenceChoice("200", "200%"));
        }
        else if (value == "privilege")
        {
            itemBox.Items.Add(new FieldEvidenceChoice("standard-user", NativeLocalizationService.Text("普通用户权限", "Standard user")));
            itemBox.Items.Add(new FieldEvidenceChoice("administrator", NativeLocalizationService.Text("管理员权限", "Administrator")));
        }
        else if (value == "security")
        {
            itemBox.Items.Add(new FieldEvidenceChoice("smartscreen-defender", NativeLocalizationService.Text("SmartScreen / Defender 安全提示", "SmartScreen / Defender prompt")));
            itemBox.Items.Add(new FieldEvidenceChoice("uac-cancel", NativeLocalizationService.Text("取消 UAC 后停止修改", "UAC cancellation stops changes")));
        }

        if (itemBox.Items.Count > 0)
        {
            itemBox.SelectedIndex = 0;
        }
    }

    private void InvokeMergeFieldEvidence()
    {
        string inputRoot;
        using (FolderBrowserDialog dialog = new FolderBrowserDialog())
        {
            dialog.Description = L("选择现场证据 JSON 所在文件夹", "Select the folder containing field evidence JSON files");
            dialog.SelectedPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            inputRoot = dialog.SelectedPath;
        }

        string outputPath;
        using (SaveFileDialog dialog = new SaveFileDialog())
        {
            dialog.Title = L("保存合并后的现场证据", "Save merged field evidence");
            dialog.Filter = L("现场证据 JSON (*.json)|*.json|所有文件 (*.*)|*.*", "Field evidence JSON (*.json)|*.json|All files (*.*)|*.*");
            dialog.FileName = "AppIconChanger-FieldEvidence-Merged.json";
            dialog.InitialDirectory = inputRoot;
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            outputPath = dialog.FileName;
        }

        RunWithUi("正在合并现场证据... / Merging field evidence...", "现场证据已合并 / Field evidence merged", delegate
        {
            string mergedPath = NativeFieldEvidenceService.Merge(inputRoot, outputPath);
            string reason;
            bool ready = NativeFieldEvidenceService.TryValidateReleaseEvidence(mergedPath, out reason);
            AppendLog("[INFO] 现场证据已合并 / Field evidence merged: " + mergedPath);
            AppendLog(ready
                ? "[OK] 发布现场证据已满足 / Release field evidence is ready."
                : "[WARN] 发布现场证据仍未补齐 / Release field evidence is still incomplete: " + reason);
            Process.Start("explorer.exe", "/select," + RuntimeContext.QuoteArg(mergedPath));

            StringBuilder message = new StringBuilder();
            message.AppendLine(L("现场证据已合并:", "Field evidence merged:"));
            message.AppendLine(mergedPath);
            message.AppendLine();
            if (ready)
            {
                message.AppendLine(L("结果: 已满足发布现场证据门禁。", "Result: The release field evidence gate is satisfied."));
            }
            else
            {
                message.AppendLine(L("结果: 仍缺少现场证据。", "Result: Field evidence is still incomplete."));
                message.AppendLine();
                message.AppendLine(L("缺口:", "Missing evidence:"));
                message.AppendLine(reason);
            }
            MessageBox.Show(this, TrimForDialog(message.ToString()), L("合并现场证据", "Merge field evidence"), MessageBoxButtons.OK, ready ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        });
    }

    private void InvokeValidateFieldEvidence()
    {
        string evidencePath;
        using (OpenFileDialog dialog = new OpenFileDialog())
        {
            dialog.Title = L("选择现场证据 JSON", "Select field evidence JSON");
            dialog.Filter = L("现场证据 JSON (*.json)|*.json|所有文件 (*.*)|*.*", "Field evidence JSON (*.json)|*.json|All files (*.*)|*.*");
            dialog.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            evidencePath = dialog.FileName;
        }

        RunWithUi("正在校验现场证据... / Validating field evidence...", "现场证据校验完成 / Field evidence checked", delegate
        {
            string reason;
            bool ready = NativeFieldEvidenceService.TryValidateReleaseEvidence(evidencePath, out reason);
            AppendLog(ready
                ? "[OK] 现场证据可用于发布验收 / Field evidence is ready for release validation: " + evidencePath
                : "[WARN] 现场证据未满足发布门禁 / Field evidence is incomplete: " + reason);

            StringBuilder message = new StringBuilder();
            message.AppendLine(L("现场证据:", "Field evidence:"));
            message.AppendLine(evidencePath);
            message.AppendLine();
            if (ready)
            {
                message.AppendLine(L("结果: 通过。现场证据已覆盖要求的操作系统、应用和 DPI 矩阵。", "Result: Passed. The field evidence covers the required OS, application and DPI matrix."));
            }
            else
            {
                message.AppendLine(L("结果: 未通过，但这不是程序错误。仍需补充真实设备证据。", "Result: Not ready. This is not a program error; more real-device evidence is required."));
                message.AppendLine();
                message.AppendLine(L("缺口:", "Missing evidence:"));
                message.AppendLine(reason);
            }
            MessageBox.Show(this, TrimForDialog(message.ToString()), L("校验现场证据", "Validate field evidence"), MessageBoxButtons.OK, ready ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        });
    }

    private void InvokeSelfIcon()
    {
        RunWithUi("正在准备更换本工具图标... / Preparing self icon update...", "已交给 Updater 处理 / Handed to updater", delegate
        {
            if (storeMode)
            {
                throw new InvalidOperationException(L("Microsoft Store 版由商店维护包签名和产品图标，不能修改自身 EXE。仍可修改其他用户快捷方式。", "The Microsoft Store edition preserves its package signature and product icon, so it cannot patch its own EXE. Other user shortcuts can still be changed."));
            }
            RequireImagePath();
            string installDir = runtime.GetInstalledDir();
            if (string.IsNullOrWhiteSpace(installDir))
            {
                throw new InvalidOperationException("无法定位已安装的 AppIconChanger。请先安装 EXE 版，再使用“更换本工具图标”。 / Installed AppIconChanger was not found. Install the EXE version first.");
            }
            string installedAppExe = Path.Combine(installDir, "AppIconChanger.exe");
            NativeAuthenticodeInfo productSignature = NativeAuthenticodeService.Probe(installedAppExe);
            if (productSignature.HasEmbeddedSignature || NativeAuthenticodeService.IsSignedStatus(productSignature.Status))
            {
                throw new InvalidOperationException("正式签名版不能修改自身 EXE 图标，否则 Authenticode 签名会失效。请只修改桌面快捷方式图标。 / The signed release cannot patch its own EXE icon because that would invalidate Authenticode. Change only its desktop shortcut icon.");
            }
            string updaterExe = Path.Combine(installDir, "AppIconChanger-Updater.exe");
            if (!File.Exists(updaterExe))
            {
                throw new FileNotFoundException("当前安装版本缺少 AppIconChanger-Updater.exe。 / The installed version is missing AppIconChanger-Updater.exe.", updaterExe);
            }

            DialogResult answer = MessageBox.Show(this,
                L("将关闭当前 AppIconChanger，由独立 Updater 替换本工具的 EXE、卸载器和快捷方式图标，然后重新打开。\r\n\r\n安装目录:\r\n", "AppIconChanger will close. The updater will replace this tool's EXE, uninstaller and shortcut icons, then relaunch it.\r\n\r\nInstall directory:\r\n") + installDir + L("\r\n\r\n继续？", "\r\n\r\nContinue?"),
                L("更换本工具图标", "Change this tool icon"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer != DialogResult.Yes)
            {
                AppendLog("[INFO] 用户取消更换本工具图标。 / User cancelled self icon update.");
                return;
            }

            string arguments =
                "-SelfIcon -ImagePath " + RuntimeContext.QuoteArg(GetImagePath()) +
                " -InstallDir " + RuntimeContext.QuoteArg(installDir) +
                " -AppExePath " + RuntimeContext.QuoteArg(Path.Combine(installDir, "AppIconChanger.exe")) +
                " -WaitForProcessId " + Process.GetCurrentProcess().Id.ToString() +
                " -Relaunch";
            ProcessStartInfo startInfo = new ProcessStartInfo();
            startInfo.FileName = updaterExe;
            startInfo.Arguments = arguments;
            startInfo.WorkingDirectory = installDir;
            startInfo.WindowStyle = ProcessWindowStyle.Hidden;
            Process.Start(startInfo);
            Close();
        });
    }

    private void ConfigureSelfIconButtonForSignature()
    {
        if (storeMode)
        {
            selfIconButton.Enabled = false;
            tips.SetToolTip(selfIconButton, L("Microsoft Store 版锁定自身图标以保持包签名；仍可修改其他用户快捷方式。", "The Microsoft Store edition locks its own icon to preserve the package signature; other user shortcuts remain supported."));
            return;
        }
        try
        {
            NativeAuthenticodeInfo signature = NativeAuthenticodeService.Probe(Application.ExecutablePath);
            if (signature.HasEmbeddedSignature || NativeAuthenticodeService.IsSignedStatus(signature.Status))
            {
                selfIconButton.Enabled = false;
                tips.SetToolTip(selfIconButton, "正式签名版已锁定自身 EXE 图标，以保持 Authenticode 有效；仍可修改桌面快捷方式图标。\r\nThe signed release locks its own EXE icon to preserve Authenticode. Its desktop shortcut icon can still be changed.");
            }
        }
        catch
        {
        }
    }

    private string GetBackupTypeValue()
    {
        if (backupTypeBox == null || backupTypeBox.SelectedIndex <= 0)
        {
            return "all";
        }

        switch (backupTypeBox.SelectedIndex)
        {
            case 1:
                return "exe";
            case 2:
                return "shortcut-only";
            case 3:
                return "pwa";
            case 4:
                return "squirrel";
            case 5:
                return "msix";
            case 6:
                return "runtime";
            default:
                return "all";
        }
    }

    private bool BackupTypeMatches(string backupType, bool hasRuntimeAssets)
    {
        string selected = GetBackupTypeValue();
        if (string.Equals(selected, "all", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (string.Equals(selected, "runtime", StringComparison.OrdinalIgnoreCase))
        {
            return hasRuntimeAssets;
        }

        return string.Equals(selected, backupType, StringComparison.OrdinalIgnoreCase);
    }

    private void AddBackupListItem(string folder, string backupType, bool hasRuntimeAssets)
    {
        NativeBackupSummary summary;
        try
        {
            summary = NativeBackupMaintenanceService.ReadSummary(folder, backupType, hasRuntimeAssets);
        }
        catch (Exception ex)
        {
            AppendLog("[WARN] 已跳过损坏的备份元数据 / Skipped invalid backup metadata: " + folder + " | " + ex.Message);
            return;
        }
        if (!BackupTypeMatches(summary.BackupType, summary.HasRuntimeAssets))
        {
            return;
        }

        backupList.Items.Add(new BackupListItem(folder, summary.BackupType, summary.HasRuntimeAssets, summary.ToDisplayString()));
    }

    private void InvokeBackupCleanup(bool previewOnly)
    {
        RunWithUi(previewOnly ? "正在预览备份清理... / Previewing backup cleanup..." : "正在清理旧备份... / Cleaning old backups...", previewOnly ? "备份清理预览完成 / Backup cleanup preview completed" : "旧备份已清理 / Old backups cleaned", delegate
        {
            RequireAppPath();
            AutoDetectTarget(false);
            if (!previewOnly)
            {
                DialogResult answer = MessageBox.Show(this,
                    L("将按当前备份类型筛选，默认保留最新 10 个备份，并删除更旧的备份文件夹。\r\n\r\n继续？", "This keeps the newest 10 backups for the selected backup type and deletes older backup folders.\r\n\r\nContinue?"),
                    L("确认清理旧备份", "Confirm backup cleanup"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes)
                {
                    AppendLog("[INFO] 用户取消备份清理。 / User cancelled backup cleanup.");
                    return;
                }
            }

            string output = NativeBackupMaintenanceService.Cleanup(GetAppPath(), GetBackupTypeValue(), 10, previewOnly);
            AppendLog(output);
            if (!previewOnly)
            {
                RefreshBackupList();
            }
        });
    }

    private void RefreshBackupList()
    {
        RunWithUi("正在刷新备份列表... / Refreshing backups...", "备份列表已刷新 / Backup list refreshed", delegate
        {
            backupList.Items.Clear();
            string appPath = GetAppPath();
            AutoDetectTarget(false);
            bool isShortcutInput = string.Equals(Path.GetExtension(appPath), ".lnk", StringComparison.OrdinalIgnoreCase);
            bool isPwaTarget = lastDetectionInfo != null &&
                (string.Equals(lastDetectionInfo.AppKind, "chrome-pwa", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(lastDetectionInfo.AppKind, "edge-pwa", StringComparison.OrdinalIgnoreCase));
            if (isShortcutInput && !isPwaTarget && lastDetectionInfo != null && !string.IsNullOrWhiteSpace(lastDetectionInfo.BackupRoot))
            {
                EnsureLegacySystemLauncherBackupsMigrated();
                string[] nativeShortcutFolders = NativeShortcutService.ListBackupFolders(lastDetectionInfo.BackupRoot, appPath);
                foreach (string folder in nativeShortcutFolders)
                {
                    AddBackupListItem(folder, "shortcut-only", false);
                }

                bool shortcutOnlyTarget = string.Equals(lastDetectionInfo.AppKind, "standard-lnk", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(lastDetectionInfo.AppKind, "system-launcher", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(lastDetectionInfo.AppKind, "wsl-ollama", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(lastDetectionInfo.AppKind, "msix-uwp", StringComparison.OrdinalIgnoreCase);
                if (shortcutOnlyTarget)
                {
                    if (backupList.Items.Count > 0)
                    {
                        backupList.SelectedIndex = 0;
                    }
                    AppendLog("[INFO] 已刷新快捷方式备份列表 / Shortcut backup list refreshed: " + backupList.Items.Count.ToString());
                    return;
                }
            }

            if (lastDetectionInfo != null &&
                string.Equals(lastDetectionInfo.AppKind, "protected-system-exe", StringComparison.OrdinalIgnoreCase))
            {
                string root = lastDetectionInfo.BackupRoot;
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                {
                    AppendLog("[INFO] 没有找到可回滚备份。 / No restorable backup was found.");
                    return;
                }

                DirectoryInfo[] systemLauncherFolders = new DirectoryInfo(root).GetDirectories();
                Array.Sort(systemLauncherFolders, delegate(DirectoryInfo a, DirectoryInfo b) { return string.Compare(b.Name, a.Name, StringComparison.OrdinalIgnoreCase); });
                foreach (DirectoryInfo folder in systemLauncherFolders)
                {
                    if (!File.Exists(Path.Combine(folder.FullName, "backup-info.txt")))
                    {
                        continue;
                    }

                    AddBackupListItem(folder.FullName, "shortcut-only", false);
                }

                if (backupList.Items.Count > 0)
                {
                    backupList.SelectedIndex = 0;
                }
                AppendLog("[INFO] 已刷新备份列表 / Backup list refreshed: " + backupList.Items.Count.ToString());
                return;
            }

            string pwaBackupRoot = ResolveChromePwaBackupRoot(appPath);
            if (!string.IsNullOrWhiteSpace(pwaBackupRoot))
            {
                if (!Directory.Exists(pwaBackupRoot))
                {
                    AppendLog("[INFO] 没有找到可回滚备份。 / No restorable backup was found.");
                    return;
                }

                DirectoryInfo[] pwaFolders = new DirectoryInfo(pwaBackupRoot).GetDirectories();
                Array.Sort(pwaFolders, delegate(DirectoryInfo a, DirectoryInfo b) { return string.Compare(b.Name, a.Name, StringComparison.OrdinalIgnoreCase); });
                foreach (DirectoryInfo folder in pwaFolders)
                {
                    if (!File.Exists(Path.Combine(folder.FullName, "backup-info.txt")))
                    {
                        continue;
                    }

                    AddBackupListItem(folder.FullName, "pwa", false);
                }

                if (backupList.Items.Count > 0)
                {
                    backupList.SelectedIndex = 0;
                }
                AppendLog("[INFO] 已刷新备份列表 / Backup list refreshed: " + backupList.Items.Count.ToString());
                return;
            }

            BackupSearchInfo squirrelBackupInfo = ResolveSquirrelBackupInfo(appPath);
            if (squirrelBackupInfo != null)
            {
                if (!Directory.Exists(squirrelBackupInfo.BackupRoot))
                {
                    AppendLog("[INFO] 没有找到可回滚备份。 / No restorable backup was found.");
                    return;
                }

                DirectoryInfo[] squirrelFolders = new DirectoryInfo(squirrelBackupInfo.BackupRoot).GetDirectories();
                Array.Sort(squirrelFolders, delegate(DirectoryInfo a, DirectoryInfo b) { return string.Compare(b.Name, a.Name, StringComparison.OrdinalIgnoreCase); });
                foreach (DirectoryInfo folder in squirrelFolders)
                {
                    string backupExe = Path.Combine(folder.FullName, squirrelBackupInfo.ExeName);
                    if (!File.Exists(backupExe))
                    {
                        continue;
                    }

                    bool hasRuntimeAssets = File.Exists(Path.Combine(folder.FullName, "runtime-assets-info.txt"));
                    AddBackupListItem(folder.FullName, "squirrel", hasRuntimeAssets);
                }

                if (backupList.Items.Count > 0)
                {
                    backupList.SelectedIndex = 0;
                }
                AppendLog("[INFO] 已刷新备份列表 / Backup list refreshed: " + backupList.Items.Count.ToString());
                return;
            }

            if (experimentalStoreBox.Checked && appPath.IndexOf("!", StringComparison.OrdinalIgnoreCase) >= 0 && !File.Exists(NormalizePath(appPath)))
            {
                AppendLog("[WARN] MSIX/UWP 当前只诊断，不提供修改或回滚，也不会启动 PowerShell 兼容后端。 / MSIX/UWP is diagnostics-only; modify/restore is unavailable and no PowerShell compatibility backend is started.");
                return;
            }

            string exePath = ResolveAppExecutable(appPath);
            string backupRoot = Path.Combine(Path.GetDirectoryName(exePath), "AppIconChanger_Backups");
            string exeName = Path.GetFileName(exePath);
            if (!Directory.Exists(backupRoot))
            {
                AppendLog("[INFO] 没有找到可回滚备份。 / No restorable backup was found.");
                return;
            }

            DirectoryInfo[] folders = new DirectoryInfo(backupRoot).GetDirectories();
            Array.Sort(folders, delegate(DirectoryInfo a, DirectoryInfo b) { return string.Compare(b.Name, a.Name, StringComparison.OrdinalIgnoreCase); });
            foreach (DirectoryInfo folder in folders)
            {
                string backupExe = Path.Combine(folder.FullName, exeName);
                if (!File.Exists(backupExe))
                {
                    continue;
                }

                bool hasRuntimeAssets = File.Exists(Path.Combine(folder.FullName, "runtime-assets-info.txt"));
                AddBackupListItem(folder.FullName, "exe", hasRuntimeAssets);
            }

            if (backupList.Items.Count > 0)
            {
                backupList.SelectedIndex = 0;
            }
            AppendLog("[INFO] 已刷新备份列表 / Backup list refreshed: " + backupList.Items.Count.ToString());
        });
    }

    private sealed class BackupSearchInfo
    {
        public readonly string BackupRoot;
        public readonly string ExeName;

        public BackupSearchInfo(string backupRoot, string exeName)
        {
            BackupRoot = backupRoot;
            ExeName = exeName;
        }
    }

    private static BackupSearchInfo ResolveSquirrelBackupInfo(string shortcutPath)
    {
        string path = NormalizePath(shortcutPath);
        if (string.IsNullOrWhiteSpace(path) || Path.GetExtension(path).ToLowerInvariant() != ".lnk" || !File.Exists(path))
        {
            return null;
        }

        try
        {
            NativeShellLinkData link = NativeShellLinkService.Read(path);
            string target = link.TargetPath;
            string arguments = link.Arguments;
            string workingDirectory = link.WorkingDirectory;
            target = Environment.ExpandEnvironmentVariables(target ?? string.Empty);
            if (!string.Equals(Path.GetFileName(target), "Update.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(target))
            {
                return null;
            }

            string processExeName = ExtractSquirrelProcessStart(arguments);
            if (string.IsNullOrWhiteSpace(processExeName) || !string.Equals(Path.GetExtension(processExeName), ".exe", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string rootDirectory = Path.GetDirectoryName(target);
            string processExe = ResolveLatestSquirrelProcessExe(rootDirectory, processExeName, workingDirectory);
            if (string.IsNullOrWhiteSpace(processExe))
            {
                return null;
            }

            return new BackupSearchInfo(Path.Combine(rootDirectory, "AppIconChanger_Backups"), Path.GetFileName(processExe));
        }
        catch
        {
            return null;
        }
    }

    private static string ExtractSquirrelProcessStart(string arguments)
    {
        return ExtractSwitchValue(arguments, "--processStart");
    }

    private static string ExtractSwitchValue(string arguments, string switchName)
    {
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return null;
        }

        int index = arguments.IndexOf(switchName, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return null;
        }

        int position = index + switchName.Length;
        while (position < arguments.Length && char.IsWhiteSpace(arguments[position]))
        {
            position++;
        }
        if (position < arguments.Length && arguments[position] == '=')
        {
            position++;
        }
        while (position < arguments.Length && char.IsWhiteSpace(arguments[position]))
        {
            position++;
        }
        if (position >= arguments.Length)
        {
            return null;
        }

        if (arguments[position] == '"')
        {
            int endQuote = arguments.IndexOf('"', position + 1);
            if (endQuote > position + 1)
            {
                return arguments.Substring(position + 1, endQuote - position - 1);
            }
            return null;
        }

        int end = position;
        while (end < arguments.Length && !char.IsWhiteSpace(arguments[end]))
        {
            end++;
        }
        if (end <= position)
        {
            return null;
        }
        return arguments.Substring(position, end - position);
    }

    private static string ResolveLatestSquirrelProcessExe(string rootDirectory, string processExeName, string workingDirectory)
    {
        if (!string.IsNullOrWhiteSpace(rootDirectory) && Directory.Exists(rootDirectory))
        {
            DirectoryInfo[] appFolders = new DirectoryInfo(rootDirectory).GetDirectories("app-*");
            Array.Sort(appFolders, delegate(DirectoryInfo a, DirectoryInfo b) { return string.Compare(b.Name, a.Name, StringComparison.OrdinalIgnoreCase); });
            foreach (DirectoryInfo folder in appFolders)
            {
                string candidate = Path.Combine(folder.FullName, processExeName);
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            string expandedWorkingDirectory = Environment.ExpandEnvironmentVariables(workingDirectory);
            string workingExe = Path.Combine(expandedWorkingDirectory, processExeName);
            if (File.Exists(workingExe))
            {
                return Path.GetFullPath(workingExe);
            }
        }

        if (string.IsNullOrWhiteSpace(rootDirectory) || !Directory.Exists(rootDirectory))
        {
            return null;
        }

        return null;
    }

    private static string ResolveChromePwaBackupRoot(string shortcutPath)
    {
        string path = NormalizePath(shortcutPath);
        if (string.IsNullOrWhiteSpace(path) || Path.GetExtension(path).ToLowerInvariant() != ".lnk" || !File.Exists(path))
        {
            return null;
        }

        try
        {
            NativeShellLinkData link = NativeShellLinkService.Read(path);
            string target = link.TargetPath;
            string arguments = link.Arguments;
            string iconLocation = link.IconLocation;
            target = Environment.ExpandEnvironmentVariables(target ?? string.Empty);
            string targetName = Path.GetFileName(target);
            if (!string.Equals(targetName, "chrome_proxy.exe", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(targetName, "msedge_proxy.exe", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string appId = ExtractChromeAppId(arguments);
            if (string.IsNullOrWhiteSpace(appId))
            {
                return null;
            }

            string iconPath = GetIconPathFromLocation(iconLocation);
            if (string.IsNullOrWhiteSpace(iconPath) || !File.Exists(iconPath))
            {
                return null;
            }

            string webAppDir = Path.GetDirectoryName(iconPath);
            if (!string.Equals(Path.GetFileName(webAppDir), "_crx_" + appId, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return Path.Combine(webAppDir, "AppIconChanger_Backups");
        }
        catch
        {
            return null;
        }
    }

    private static string ExtractChromeAppId(string arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return null;
        }

        int index = arguments.IndexOf("--app-id", StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return null;
        }

        int position = index + "--app-id".Length;
        while (position < arguments.Length && char.IsWhiteSpace(arguments[position]))
        {
            position++;
        }
        if (position < arguments.Length && arguments[position] == '=')
        {
            position++;
        }
        while (position < arguments.Length && char.IsWhiteSpace(arguments[position]))
        {
            position++;
        }

        if (position >= arguments.Length)
        {
            return null;
        }

        if (arguments[position] == '"')
        {
            int endQuote = arguments.IndexOf('"', position + 1);
            if (endQuote > position + 1)
            {
                return arguments.Substring(position + 1, endQuote - position - 1);
            }
            return null;
        }

        int end = position;
        while (end < arguments.Length && !char.IsWhiteSpace(arguments[end]))
        {
            end++;
        }
        if (end <= position)
        {
            return null;
        }
        return arguments.Substring(position, end - position);
    }

    private static string GetIconPathFromLocation(string iconLocation)
    {
        if (string.IsNullOrWhiteSpace(iconLocation))
        {
            return null;
        }

        string value = iconLocation.Trim();
        int comma = value.LastIndexOf(',');
        if (comma > 0)
        {
            string suffix = value.Substring(comma + 1).Trim();
            int unused;
            if (int.TryParse(suffix, out unused))
            {
                value = value.Substring(0, comma);
            }
        }

        value = value.Trim().Trim('"');
        value = Environment.ExpandEnvironmentVariables(value);
        try
        {
            return Path.GetFullPath(value);
        }
        catch
        {
            return value;
        }
    }

    private void InvokeRollback(bool selected)
    {
        RunWithUi(selected ? "正在回滚所选备份... / Restoring selected backup..." : "正在回滚最近备份... / Restoring latest backup...", selected ? "所选备份已回滚 / Selected backup restored" : "最近备份已回滚 / Latest backup restored", delegate
        {
            RequireAppPath();
            AutoDetectTarget(false);
            DialogResult answer = MessageBox.Show(this,
                L("回滚会先保存当前状态，再按备份类型恢复对应内容。快捷方式备份不会修改目标 EXE。继续？", "Restore saves the current state first, then restores only the content covered by the selected backup type. Shortcut backups never modify the target EXE. Continue?"),
                L("确认回滚", "Confirm restore"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer != DialogResult.Yes)
            {
                AppendLog("[INFO] 用户取消回滚。 / User cancelled restore.");
                return;
            }

            List<string> args = new List<string>();
            args.Add(GetAppPath());
            args.Add("-NoDialogs");
            args.Add("-Force");
            if (experimentalAssetsBox.Checked)
            {
                args.Add("-ExperimentalAssetScanDepth");
                args.Add(GetExperimentalDepthValue());
            }
            if (experimentalStoreBox.Checked)
            {
                args.Add("-ExperimentalStoreApps");
            }
            string selectedBackupPath = null;
            BackupListItem selectedBackupItem = null;
            if (selected)
            {
                selectedBackupItem = backupList.SelectedItem as BackupListItem;
                if (selectedBackupItem != null)
                {
                    selectedBackupPath = selectedBackupItem.Folder;
                }
                else if (!string.IsNullOrWhiteSpace(rollbackBox.Text))
                {
                    selectedBackupPath = NormalizePath(rollbackBox.Text);
                }
                if (string.IsNullOrWhiteSpace(selectedBackupPath))
                {
                    throw new InvalidOperationException("请先选择一个备份，或填写回滚备份路径。 / Select a backup or enter a backup path first.");
                }
                args.Add("-RestoreBackupPath");
                args.Add(selectedBackupPath);
            }
            else
            {
                args.Add("-RestoreLatest");
            }

            if (storeMode && selectedBackupItem != null &&
                !string.Equals(selectedBackupItem.BackupType, "pwa", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(selectedBackupItem.BackupType, "shortcut-only", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(L("Store 版只能回滚快捷方式或 PWA 备份；EXE 和运行时资产备份请使用桌面完整版。", "The Store edition can only restore shortcut or PWA backups. Use the full desktop edition for EXE or runtime-asset backups."));
            }

            if (lastDetectionInfo != null &&
                string.Equals(lastDetectionInfo.ExecutionKind, "system-launcher", StringComparison.OrdinalIgnoreCase))
            {
                selectedBackupPath = MapLegacyBackupSelection(selectedBackupPath, EnsureLegacySystemLauncherBackupsMigrated());
            }

            bool nativePwaRestore = string.Equals(Path.GetExtension(GetAppPath()), ".lnk", StringComparison.OrdinalIgnoreCase) &&
                ((selected && ((selectedBackupItem != null && string.Equals(selectedBackupItem.BackupType, "pwa", StringComparison.OrdinalIgnoreCase)) ||
                    IsPwaBackupFolder(selectedBackupPath))) ||
                 (!selected && lastDetectionInfo != null &&
                    (string.Equals(lastDetectionInfo.AppKind, "chrome-pwa", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(lastDetectionInfo.AppKind, "edge-pwa", StringComparison.OrdinalIgnoreCase))));
            if (nativePwaRestore)
            {
                bool pwaElevated = false;
                if (!storeMode && !IsAdmin() && ShortcutLikelyNeedsAdmin(GetAppPath()))
                {
                    DialogResult pwaAdminAnswer = MessageBox.Show(this,
                        L("该 PWA 快捷方式位于受保护位置。是否申请一次管理员权限并回滚 PWA 图标源？", "This PWA shortcut is in a protected location. Request UAC once and restore its icon source?"),
                        L("需要管理员权限", "Administrator permission required"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (pwaAdminAnswer != DialogResult.Yes)
                    {
                        AppendLog("[INFO] 用户取消管理员权限请求。 / User cancelled administrator permission request.");
                        return;
                    }
                    pwaElevated = true;
                }

                string pwaOutput = pwaElevated
                    ? RunElevatedNativePwaRestore(GetAppPath(), selectedBackupPath, refreshCacheBox.Checked)
                    : NativePwaService.Restore(GetAppPath(), selectedBackupPath, refreshCacheBox.Checked).Output;
                AppendLog(pwaOutput);
                MessageBox.Show(this, L("PWA 图标源、MD5 和快捷方式已回滚；浏览器宿主未修改。", "PWA icon source, MD5 and shortcuts restored; browser host unchanged."), NativeLocalizationService.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            bool nativeShortcutRestore = string.Equals(Path.GetExtension(GetAppPath()), ".lnk", StringComparison.OrdinalIgnoreCase) &&
                ((selected && ((selectedBackupItem != null && string.Equals(selectedBackupItem.BackupType, "shortcut-only", StringComparison.OrdinalIgnoreCase)) ||
                    IsShortcutOnlyBackupFolder(selectedBackupPath))) ||
                 (!selected && lastDetectionInfo != null &&
                    (string.Equals(lastDetectionInfo.AppKind, "standard-lnk", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(lastDetectionInfo.AppKind, "system-launcher", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(lastDetectionInfo.AppKind, "wsl-ollama", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(lastDetectionInfo.AppKind, "msix-uwp", StringComparison.OrdinalIgnoreCase))));
            if (nativeShortcutRestore)
            {
                bool nativeElevated = false;
                if (!storeMode && !IsAdmin() && ShortcutLikelyNeedsAdmin(GetAppPath()))
                {
                    DialogResult nativeAdminAnswer = MessageBox.Show(this,
                        L("该快捷方式位于受保护位置。是否申请一次管理员权限并只回滚快捷方式？", "This shortcut is in a protected location. Request UAC once and restore only the shortcut?"),
                        L("需要管理员权限", "Administrator permission required"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (nativeAdminAnswer != DialogResult.Yes)
                    {
                        AppendLog("[INFO] 用户取消管理员权限请求。 / User cancelled administrator permission request.");
                        return;
                    }
                    nativeElevated = true;
                }

                string nativeOutput = nativeElevated
                    ? RunElevatedNativeShortcutRestore(GetAppPath(), GetNativeShortcutBackupRoot(GetAppPath()), selectedBackupPath, refreshCacheBox.Checked)
                    : NativeShortcutService.Restore(GetAppPath(), GetNativeShortcutBackupRoot(GetAppPath()), selectedBackupPath, refreshCacheBox.Checked).Output;
                AppendLog(nativeOutput);
                MessageBox.Show(this, L("快捷方式回滚完成，目标 EXE 未修改。", "Shortcut restore completed; the target EXE was not modified."), NativeLocalizationService.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string nativeExeBackupPath = selected ? selectedBackupPath : null;
            if (!selected)
            {
                try
                {
                    string[] nativeExeBackups = NativeExeIconService.ListBackupFolders(GetAppPath());
                    if (nativeExeBackups.Length > 0) nativeExeBackupPath = nativeExeBackups[0];
                }
                catch
                {
                    nativeExeBackupPath = null;
                }
            }
            if (IsExeBackupFolder(nativeExeBackupPath))
            {
                bool exeElevated = false;
                if (!storeMode && !IsAdmin())
                {
                    DialogResult exeAdminAnswer = MessageBox.Show(this,
                        L("EXE 回滚通常需要管理员权限。是否申请一次管理员权限并执行原生回滚？", "EXE restore usually needs administrator permission. Request UAC once and run the native restore?"),
                        L("需要管理员权限", "Administrator permission required"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (exeAdminAnswer != DialogResult.Yes)
                    {
                        AppendLog("[INFO] 用户取消管理员权限请求。 / User cancelled administrator permission request.");
                        return;
                    }
                    exeElevated = true;
                }
                string nativeExeOutput = exeElevated
                    ? RunElevatedNativeExeRestore(GetAppPath(), nativeExeBackupPath, refreshCacheBox.Checked)
                    : NativeExeIconService.Restore(GetAppPath(), nativeExeBackupPath, refreshCacheBox.Checked).Output;
                AppendLog(nativeExeOutput);
                MessageBox.Show(this, L("EXE 原生回滚完成。", "Native EXE restore completed."), NativeLocalizationService.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            throw new InvalidOperationException("该备份类型无法由原生核心安全回滚。未启动 PowerShell 兼容后端。 / This backup type cannot be safely restored by Native Core. No PowerShell compatibility backend was started.");
        });
    }

    private void OpenExeFolder()
    {
        try
        {
            AutoDetectTarget(false);
            if (lastDetectionInfo != null &&
                (string.Equals(lastDetectionInfo.AppKind, "system-launcher", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(lastDetectionInfo.AppKind, "wsl-ollama", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(lastDetectionInfo.AppKind, "msix-uwp", StringComparison.OrdinalIgnoreCase)))
            {
                Process.Start("explorer.exe", "/select," + RuntimeContext.QuoteArg(GetAppPath()));
                return;
            }

            string exePath = ResolveAppExecutable(GetAppPath());
            Process.Start("explorer.exe", "/select," + RuntimeContext.QuoteArg(exePath));
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private void OpenIconFolder()
    {
        Directory.CreateDirectory(runtime.IconStore);
        Process.Start("explorer.exe", RuntimeContext.QuoteArg(runtime.IconStore));
    }

    private string GetBasicPlanText()
    {
        RequireAppPath();
        string appPath = GetAppPath();
        if (Path.GetExtension(appPath).ToLowerInvariant() != ".lnk")
        {
            throw new InvalidOperationException("基础方案只支持 .lnk 快捷方式。要处理 EXE，请勾选“同步 EXE 图标资源”。 / Basic mode only supports .lnk shortcuts. To handle EXE icons, enable Sync EXE icon.");
        }

        StringBuilder builder = new StringBuilder();
        bool brokenShortcut = lastDetectionInfo != null && string.Equals(lastDetectionInfo.AppKind, "broken-lnk", StringComparison.OrdinalIgnoreCase);
        builder.AppendLine("AppIconChanger 预检查 / Plan");
        builder.AppendLine("====================");
        builder.AppendLine(brokenShortcut
            ? "Mode: 仅诊断，先修复快捷方式目标 / Diagnostics only; repair the shortcut target first"
            : "Mode: 只改桌面/快捷方式图标 / Shortcut icon only");
        if (lastDetectionInfo != null && !string.IsNullOrWhiteSpace(lastDetectionInfo.AppKind))
        {
            builder.AppendLine("AppKind: " + lastDetectionInfo.AppKind);
            builder.AppendLine("Confidence: " + lastDetectionInfo.Confidence);
            builder.AppendLine("RiskLevel: " + lastDetectionInfo.RiskLevel);
            builder.AppendLine("OperationRisk: " + (brokenShortcut ? "blocked" : "safe"));
            builder.AppendLine("SignatureStatus: " + EmptyToNone(lastDetectionInfo.SignatureStatus));
            builder.AppendLine("ExpectedSignatureImpact: " + NativeAuthenticodeService.GetExpectedImpact(lastDetectionInfo.SignatureStatus, false));
            builder.AppendLine("RecommendedActions: " + (string.IsNullOrWhiteSpace(lastDetectionInfo.RecommendedActions) ? "<none>" : lastDetectionInfo.RecommendedActions));
            builder.AppendLine("DisabledActions: " + (string.IsNullOrWhiteSpace(lastDetectionInfo.DisabledActions) ? "<none>" : lastDetectionInfo.DisabledActions));
            builder.AppendLine("Resolved EXE: " + (string.IsNullOrWhiteSpace(lastDetectionInfo.ResolvedExe) ? "<none>" : lastDetectionInfo.ResolvedExe));
            if (string.Equals(lastDetectionInfo.AppKind, "broken-lnk", StringComparison.OrdinalIgnoreCase))
            {
                builder.AppendLine("Detection: " + EmptyToNone(lastDetectionInfo.Reason));
            }
        }
        builder.AppendLine("Shortcut: " + appPath);
        builder.AppendLine("Image: " + (string.IsNullOrWhiteSpace(GetImagePathOrEmpty()) ? "<未选择 / Not selected>" : GetImagePathOrEmpty()));
        builder.AppendLine("Icon store: " + runtime.IconStore);
        builder.AppendLine("Backup root: " + GetNativeShortcutBackupRoot(appPath));
        builder.AppendLine("Needs admin: " + (ShortcutLikelyNeedsAdmin(appPath) ? "likely" : "not obvious"));
        builder.AppendLine("Risk summary:");
        if (brokenShortcut)
        {
            builder.AppendLine("- 当前快捷方式目标不存在，未执行任何修改；请先修复目标。 / The shortcut target is missing; no change will be made until it is repaired.");
            builder.AppendLine("- 唯一迁移候选仅作为证据显示，工具不会自动改写快捷方式。 / A unique relocated candidate is shown only as evidence; the tool will not rewrite the shortcut automatically.");
        }
        else
        {
            builder.AppendLine("- 只修改快捷方式 IconLocation，不修改软件本体。 / Only changes shortcut IconLocation; app files are not modified.");
            builder.AppendLine("- 修改前保存完整快捷方式；回滚仅恢复 .lnk。 / The complete shortcut is backed up first; restore only replaces the .lnk.");
            builder.AppendLine("- 删除 Icons 数据目录会让快捷方式图标路径失效。 / Deleting the Icons data folder will break the shortcut icon path.");
        }
        return builder.ToString();
    }

    private List<string> NewPatchArgs(bool planOnly, bool requireImage)
    {
        RequireAppPath();
        if (requireImage)
        {
            RequireImagePath();
        }

        List<string> args = new List<string>();
        args.Add(GetAppPath());
        if (!string.IsNullOrWhiteSpace(GetImagePathOrEmpty()))
        {
            args.Add(GetImagePath());
        }
        args.Add("-NoDialogs");
        if (planOnly)
        {
            args.Add("-PlanOnly");
        }
        else
        {
            args.Add("-Force");
        }
        if (patchRuntimeBox.Checked)
        {
            args.Add("-PatchRuntimeAssets");
        }
        if (experimentalAssetsBox.Checked)
        {
            args.Add("-ExperimentalAssetScanDepth");
            args.Add(GetExperimentalDepthValue());
        }
        if (experimentalStoreBox.Checked)
        {
            args.Add("-ExperimentalStoreApps");
        }
        return args;
    }

    private bool UseAdvanced()
    {
        if (IsNativePwaTarget())
        {
            return false;
        }
        return patchExeBox.Checked || patchRuntimeBox.Checked || experimentalStoreBox.Checked;
    }

    private string GetExperimentalDepthValue()
    {
        if (!experimentalAssetsBox.Checked)
        {
            return "Off";
        }
        if (experimentalDepthBox.SelectedIndex == 2)
        {
            return "Deep";
        }
        if (experimentalDepthBox.SelectedIndex == 1)
        {
            return "Medium";
        }
        return "Shallow";
    }

    private string ResolveAppExecutable(string inputPath)
    {
        string path = NormalizePath(inputPath);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new NativeInputValidationException("请先选择或填写程序 EXE / 快捷方式。 / Select or enter a program EXE or shortcut first.");
        }

        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".lnk")
        {
            path = ResolveShortcutTarget(path);
            ext = Path.GetExtension(path).ToLowerInvariant();
        }

        if (ext != ".exe")
        {
            throw new InvalidOperationException("请选择 EXE 或指向 EXE 的快捷方式 / Select an EXE or a shortcut that points to an EXE: " + path);
        }

        string directory = Path.GetDirectoryName(path);
        string baseName = Path.GetFileNameWithoutExtension(path);
        string nested = Path.Combine(directory, "app", baseName + ".exe");
        if (File.Exists(nested))
        {
            return Path.GetFullPath(nested);
        }

        return Path.GetFullPath(path);
    }

    private static string ResolveShortcutTarget(string shortcutPath)
    {
        string target = NativeShellLinkService.Read(shortcutPath).TargetPath;
        if (string.IsNullOrWhiteSpace(target))
        {
            throw new InvalidOperationException("快捷方式没有目标 / Shortcut has no target: " + shortcutPath);
        }
        return Environment.ExpandEnvironmentVariables(target);
    }

    private void RunWithUi(string busyText, string doneText, Action action)
    {
        string previousOperationId = currentOperationId;
        operationSequence++;
        currentOperationId = "OP-" + operationSequence.ToString("D4");
        string localizedBusyText = NativeLocalizationService.LocalizeDisplayText(busyText);
        string localizedDoneText = NativeLocalizationService.LocalizeDisplayText(doneText);
        statusLabel.Text = localizedBusyText;
        Cursor oldCursor = Cursor.Current;
        Cursor.Current = Cursors.WaitCursor;
        try
        {
            AppendLog(L("[INFO] 操作开始: ", "[INFO] Operation started: ") + localizedBusyText);
            action();
            statusLabel.Text = localizedDoneText;
        }
        catch (NativeInputValidationException ex)
        {
            AppendLog("[WARN] " + ex.Message);
            statusLabel.Text = L("等待输入", "Input required");
            MessageBox.Show(this, NativeLocalizationService.LocalizeDisplayText(ex.Message), L("请先完成输入", "Input required"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (NativeUnsupportedTargetException ex)
        {
            AppendLog("[BLOCKED] " + ex.Message);
            statusLabel.Text = L("当前目标不支持", "Target unsupported");
            MessageBox.Show(this, NativeLocalizationService.LocalizeDisplayText(ex.Message), L("操作已停止", "Operation blocked"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            AppendLog("[ERROR] " + ex.Message);
            statusLabel.Text = L("失败", "Failed");
            ShowError(BuildFailureDialogText(busyText, ex));
        }
        finally
        {
            Cursor.Current = oldCursor;
            currentOperationId = previousOperationId;
        }
    }

    private string BuildFailureDialogText(string operation, Exception ex)
    {
        StringBuilder builder = new StringBuilder();
        builder.AppendLine(L("操作失败", "Operation failed"));
        builder.AppendLine();
        builder.AppendLine(L("执行步骤: ", "Step: ") + NativeLocalizationService.LocalizeDisplayText(EmptyToNone(operation)));
        builder.AppendLine(L("失败对象: ", "Target: ") + CompactPathForUi(EmptyToNone(GetAppPathOrEmpty()), 92));
        builder.AppendLine(L("图片: ", "Image: ") + CompactPathForUi(EmptyToNone(GetImagePathOrEmpty()), 92));
        builder.AppendLine(L("是否管理员: ", "Administrator: ") + (IsAdmin() ? L("是", "yes") : L("否", "no")));

        if (lastDetectionInfo != null && !string.IsNullOrWhiteSpace(lastDetectionInfo.AppKind))
        {
            builder.AppendLine(L("识别类型: ", "App type: ") + MapAppKindLabel(lastDetectionInfo.AppKind) + " (" + lastDetectionInfo.AppKind + ")");
            builder.AppendLine(L("机制风险: ", "Mechanism risk: ") + MapRiskLabel(lastDetectionInfo.RiskLevel));
            builder.AppendLine(L("操作风险: ", "Operation risk: ") + MapRiskLabel(NativeAuthenticodeService.GetOperationRisk(lastDetectionInfo.SignatureStatus, patchExeBox.Checked)));
            builder.AppendLine(L("数字签名: ", "Signature: ") + EmptyToNone(lastDetectionInfo.SignatureStatus));
            builder.AppendLine(L("发布者: ", "Signer: ") + EmptyToNone(lastDetectionInfo.SignerSubject));
            builder.AppendLine(L("推荐方案: ", "Recommended: ") + FormatActionList(lastDetectionInfo.RecommendedActions, false));
            builder.AppendLine(L("禁用原因: ", "Disabled: ") + FormatActionList(lastDetectionInfo.DisabledActions, true));
        }

        builder.AppendLine();
        builder.AppendLine(L("失败原因:", "Reason:"));
        builder.AppendLine(ex == null || string.IsNullOrWhiteSpace(ex.Message) ? "<unknown>" : NativeLocalizationService.LocalizeDisplayText(ex.Message));
        if (ex != null && ex.InnerException != null && !string.IsNullOrWhiteSpace(ex.InnerException.Message))
        {
            builder.AppendLine("Inner: " + ex.InnerException.Message);
        }

        NativeFailureAnalysis analysis = AnalyzeFailureForDialog(operation, ex);
        builder.AppendLine();
        builder.AppendLine(L("失败分类: ", "Failure IDs: ") + FormatFailureIds(analysis.FailureIds));
        builder.AppendLine(L("主要结论: ", "Primary finding: ") + EmptyToNone(analysis.PrimaryFindingId));
        builder.AppendLine();
        builder.AppendLine(L("建议下一步:", "Suggested next steps:"));
        foreach (string suggestion in analysis.NextActions)
        {
            builder.AppendLine("- " + NativeLocalizationService.LocalizeDisplayText(suggestion));
        }
        builder.AppendLine(L("- 可点击“复制完整日志”或“问题包”发送给维护者。", "- Use Copy full log or Issue package when reporting this."));

        return TrimForDialog(builder.ToString());
    }

    private NativeFailureAnalysis AnalyzeFailureForDialog(string operation, Exception ex)
    {
        StringBuilder log = new StringBuilder();
        log.AppendLine(EmptyToNone(operation));
        if (ex != null)
        {
            log.AppendLine(ex.GetType().Name + ": " + EmptyToNone(ex.Message));
            if (ex.InnerException != null) log.AppendLine("Inner: " + ex.InnerException.GetType().Name + ": " + ex.InnerException.Message);
        }
        if (logBox != null && !string.IsNullOrWhiteSpace(logBox.Text))
        {
            string recent = logBox.Text;
            if (recent.Length > 12000) recent = recent.Substring(recent.Length - 12000);
            log.AppendLine(recent);
        }

        NativeFailureAnalysis analysis = NativeIssueWorkflowService.Analyze(GetAppPathOrEmpty(), log.ToString(), lastDetectionInfo);
        if (analysis.NextActions == null || analysis.NextActions.Length == 0)
        {
            analysis.NextActions = new string[]
            {
                "先运行预检查，再导出新的问题包并保留原始错误文本。 / Run Plan first, then export a new issue package with the original error text."
            };
        }
        return analysis;
    }

    private static string FormatFailureIds(string[] ids)
    {
        return ids == null || ids.Length == 0 ? "<none>" : string.Join(", ", ids);
    }

    private void AppendLog(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        string localizedText = NativeLocalizationService.LocalizeDisplayText(text);
        string[] lines = localizedText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        foreach (string rawLine in lines)
        {
            string line = rawLine.TrimEnd();
            if (line.Length == 0)
            {
                logBox.AppendText("\r\n");
                continue;
            }
            logBox.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "][" + currentOperationId + "] " + line + "\r\n");
        }
        logBox.SelectionStart = logBox.TextLength;
        logBox.ScrollToCaret();
    }

    private string BuildFullLogText()
    {
        string text = logBox == null ? "" : logBox.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            return "";
        }

        StringBuilder builder = new StringBuilder();
        builder.AppendLine("App Icon Changer GUI Log / 应用图标更换器界面日志");
        builder.AppendLine("ExportedAt: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        builder.AppendLine("ToolVersion: " + GetToolVersionForLog());
        builder.AppendLine("UILanguage: " + NativeLocalizationService.CurrentLanguageCode);
        builder.AppendLine("Context: CurrentContextAtExport; historical entries retain their own operation IDs");
        builder.AppendLine("Executable: " + Application.ExecutablePath);
        builder.AppendLine("ExecutableSHA256: " + NativeDiagnosticsService.ComputeFileSha256(Application.ExecutablePath));
        builder.AppendLine("SelectedApplication: " + EmptyToNone(GetAppPathOrEmpty()));
        builder.AppendLine("SelectedImage: " + EmptyToNone(GetImagePathOrEmpty()));
        if (lastDetectionInfo != null && !string.IsNullOrWhiteSpace(lastDetectionInfo.AppKind))
        {
            builder.AppendLine("AppKind: " + lastDetectionInfo.AppKind);
            builder.AppendLine("RiskLevel: " + lastDetectionInfo.RiskLevel);
            builder.AppendLine("OperationRisk: " + EmptyToNone(patchExeBox.Checked ? NativeAuthenticodeService.GetOperationRisk(lastDetectionInfo.SignatureStatus, true) : "safe"));
            builder.AppendLine("SignatureStatus: " + EmptyToNone(lastDetectionInfo.SignatureStatus));
            builder.AppendLine("SignerSubject: " + EmptyToNone(lastDetectionInfo.SignerSubject));
            builder.AppendLine("SignatureStatusCode: " + EmptyToNone(lastDetectionInfo.SignatureStatusCode));
            builder.AppendLine("ExpectedSignatureImpact: " + EmptyToNone(patchExeBox.Checked ? NativeAuthenticodeService.GetExpectedImpact(lastDetectionInfo.SignatureStatus, true) : NativeAuthenticodeService.GetExpectedImpact(lastDetectionInfo.SignatureStatus, false)));
            builder.AppendLine("RecommendedActions: " + (string.IsNullOrWhiteSpace(lastDetectionInfo.RecommendedActions) ? "<none>" : lastDetectionInfo.RecommendedActions));
            builder.AppendLine("DisabledActions: " + (string.IsNullOrWhiteSpace(lastDetectionInfo.DisabledActions) ? "<none>" : lastDetectionInfo.DisabledActions));
        }
        builder.AppendLine();
        builder.Append(text.TrimEnd());
        builder.AppendLine();
        return builder.ToString();
    }

    private void InvokeCopyLog()
    {
        try
        {
            string text = BuildFullLogText();
            if (string.IsNullOrWhiteSpace(text))
            {
                MessageBox.Show(this, L("当前没有可复制的日志。", "There is no log to copy yet."), L("复制完整日志", "Copy full log"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Clipboard.SetText(text);
            statusLabel.Text = L("完整日志已复制", "Full log copied");
            MessageBox.Show(this, L("完整日志已复制到剪贴板。", "Full log copied to clipboard."), L("复制完整日志", "Copy full log"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            ShowError(L("复制日志失败:\r\n", "Failed to copy log:\r\n") + ex.Message);
        }
    }

    private static string GetToolVersionForLog()
    {
        string version = Environment.GetEnvironmentVariable("APPICONCHANGER_TOOL_VERSION");
        return string.IsNullOrWhiteSpace(version) ? "0.3.2-beta-localization-v1" : version;
    }

    private static string EmptyToNone(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "<none>" : value;
    }

    private string GetAppPath()
    {
        return NormalizePath(appBox.Text);
    }

    private string GetAppPathOrEmpty()
    {
        return string.IsNullOrWhiteSpace(appBox.Text) ? string.Empty : NormalizePath(appBox.Text);
    }

    private string GetImagePath()
    {
        return NormalizePath(imageBox.Text);
    }

    private string GetImagePathOrEmpty()
    {
        return string.IsNullOrWhiteSpace(imageBox.Text) ? string.Empty : NormalizePath(imageBox.Text);
    }

    private void RequireAppPath()
    {
        string path = GetAppPath();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new NativeInputValidationException("请先选择快捷方式 / EXE。 / Select a shortcut or EXE first.");
        }
    }

    private void RequireImagePath()
    {
        string path = GetImagePath();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new NativeInputValidationException("请先选择图片或 ICO。 / Select an image or ICO first.");
        }
        if (!IsImageExtension(Path.GetExtension(path).ToLowerInvariant()))
        {
            throw new InvalidOperationException("不支持的图片格式 / Unsupported image format: " + Path.GetExtension(path));
        }
    }

    private static string NormalizePath(string path)
    {
        if (path == null)
        {
            return string.Empty;
        }
        return path.Trim().Trim('"');
    }

    private static bool IsImageExtension(string ext)
    {
        return ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif" || ext == ".tif" || ext == ".tiff" || ext == ".ico" || ext == ".webp";
    }

    private static bool IsAdmin()
    {
        WindowsIdentity identity = WindowsIdentity.GetCurrent();
        WindowsPrincipal principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static bool ShortcutLikelyNeedsAdmin(string path)
    {
        string clean = NormalizePath(path);
        string commonDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        string commonStartMenu = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu);
        return StartsWithRoot(clean, commonDesktop) || StartsWithRoot(clean, commonStartMenu);
    }

    private static bool StartsWithRoot(string path, string root)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root))
        {
            return false;
        }
        string normalizedRoot = root.TrimEnd('\\') + "\\";
        return path.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static bool LooksLikeAccessDenied(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return false;
        }
        return message.IndexOf("denied", StringComparison.OrdinalIgnoreCase) >= 0 ||
            message.IndexOf("拒绝访问", StringComparison.OrdinalIgnoreCase) >= 0 ||
            message.IndexOf("无法保存", StringComparison.OrdinalIgnoreCase) >= 0 ||
            message.IndexOf("Could not save", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string TrimForDialog(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }
        if (text.Length <= 4000)
        {
            return text;
        }
        return text.Substring(0, 4000) + "\r\n...";
    }

    private void ShowError(string message)
    {
        MessageBox.Show(this, NativeLocalizationService.LocalizeDisplayText(message), NativeLocalizationService.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }
}

internal static class Program
{
    internal static string BuildFatalStartupErrorText(Exception ex)
    {
        bool isAdmin = false;
        try
        {
            WindowsIdentity identity = WindowsIdentity.GetCurrent();
            WindowsPrincipal principal = new WindowsPrincipal(identity);
            isAdmin = principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
        }

        string reason = ex == null || string.IsNullOrWhiteSpace(ex.Message)
            ? NativeLocalizationService.Text("未知启动错误。", "Unknown startup error.")
            : NativeLocalizationService.LocalizeDisplayText(ex.Message);
        StringBuilder message = new StringBuilder();
        message.AppendLine(NativeLocalizationService.Text("启动失败", "Startup failed"));
        message.AppendLine("==============================");
        message.AppendLine(NativeLocalizationService.Text("失败对象: ", "Target: ") + Application.ExecutablePath);
        message.AppendLine(NativeLocalizationService.Text("是否管理员: ", "Administrator: ") + (isAdmin ? NativeLocalizationService.Text("是", "Yes") : NativeLocalizationService.Text("否", "No")));
        message.AppendLine(NativeLocalizationService.Text("失败原因:", "Reason:"));
        message.AppendLine(reason);
        message.AppendLine();
        message.AppendLine(NativeLocalizationService.Text("建议下一步:", "Suggested next steps:"));
        message.AppendLine(NativeLocalizationService.Text("1. 关闭程序后重新启动。", "1. Close the app and start it again."));
        message.AppendLine(NativeLocalizationService.Text("2. 运行 AppIconChanger-SelfTest.exe 并保留报告。", "2. Run AppIconChanger-SelfTest.exe and keep the report."));
        message.AppendLine(NativeLocalizationService.Text("3. 若持续失败，请重新安装当前版本。", "3. Reinstall the current version if the failure continues."));
        return message.ToString().TrimEnd();
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            NativeLocalizationService.Initialize(args);
            if (HasArg(args, "--native-core-selftest"))
            {
                NativeDpiService.AssertConfigurationFile();
                NativeDpiService.SelfTest();
                NativeDistributionService.SelfTest();
                NativeShortcutService.SelfTest();
                NativeAppDetectionService.SelfTest();
                NativeAuthenticodeService.SelfTest();
                NativePwaService.SelfTest();
                NativeDiagnosticsService.SelfTest();
                NativeBackupMaintenanceService.SelfTest();
                NativeCompatibilityCatalog.SelfTest();
                if (!NativeDistributionService.IsStoreMode)
                {
                    NativeExeIconService.SelfTest();
                    NativeSelfIconUpdaterService.SelfTest();
                    NativeManagedAppProfileService.SelfTest();
                    NativeManagedAppDriftService.SelfTest();
                }
                NativeManagedAppReapplyService.SelfTest();
                string selfTestOutput = NativeDistributionService.IsStoreMode
                    ? "Native Core Store safety self-test passed."
                    : "Native Core self-test passed.";
                WriteNativeCommandResult(GetArgValue(args, "--result"), selfTestOutput);
                Console.WriteLine(selfTestOutput);
                return 0;
            }
            if (HasArg(args, "--native-shortcut-apply"))
            {
                return RunNativeShortcutCommand(args);
            }
            if (HasArg(args, "--native-shortcut-restore"))
            {
                return RunNativeShortcutRestoreCommand(args);
            }
            if (HasArg(args, "--native-pwa-apply"))
            {
                return RunNativePwaApplyCommand(args);
            }
            if (HasArg(args, "--native-pwa-restore"))
            {
                return RunNativePwaRestoreCommand(args);
            }
            if (HasArg(args, "--native-exe-apply"))
            {
                return RunNativeExeApplyCommand(args);
            }
            if (HasArg(args, "--native-exe-restore"))
            {
                return RunNativeExeRestoreCommand(args);
            }
            if (HasArg(args, "--native-managed-reapply"))
            {
                return RunNativeManagedReapplyCommand(args);
            }
            if (HasArg(args, "--native-detect"))
            {
                return RunNativeDetectionCommand(args);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (!HasArg(args, "-SelfTest") && !NativeSettingsService.HasLanguageSetting() && !NativeLocalizationService.HasExplicitLanguageArgument)
            {
                NativeLocalizationService.PromptAndSaveLanguage(null, false);
            }
            using (RuntimeContext runtime = RuntimeContext.Create())
            {
                using (NativeMainForm form = new NativeMainForm(runtime))
                {
                    if (HasArg(args, "-SelfTest"))
                    {
                        NativeDpiService.AssertPerMonitorV2(true);
                        NativeDpiService.SelfTest();
                        NativeDistributionService.SelfTest();
                        NativeShortcutService.SelfTest();
                        NativeAppDetectionService.SelfTest();
                        NativeAuthenticodeService.SelfTest();
                        NativePwaService.SelfTest();
                        NativeDiagnosticsService.SelfTest();
                        NativeBackupMaintenanceService.SelfTest();
                        NativeCompatibilityCatalog.SelfTest();
                        if (!NativeDistributionService.IsStoreMode)
                        {
                            NativeExeIconService.SelfTest();
                            NativeSelfIconUpdaterService.SelfTest();
                            NativeManagedAppProfileService.SelfTest();
                            NativeManagedAppDriftService.SelfTest();
                        }
                        NativeManagedAppReapplyService.SelfTest();
                        NativeSettingsService.SelfTest();
                        NativeLocalizationService.SelfTest();
                        form.AssertSelfTest();
                        string guiSelfTestOutput = NativeDistributionService.IsStoreMode
                            ? "Native GUI and Core Store safety self-test passed."
                            : "Native GUI and Core self-test passed.";
                        WriteNativeCommandResult(GetArgValue(args, "--result"), guiSelfTestOutput);
                        Console.WriteLine(guiSelfTestOutput);
                        return 0;
                    }

                    Application.Run(form);
                }
            }
            return 0;
        }
        catch (Exception ex)
        {
            WriteNativeCommandResult(GetArgValue(args, "--result"), ex.ToString());
            try
            {
                Console.Error.WriteLine(ex.ToString());
            }
            catch
            {
            }
            try
            {
                if (!HasArg(args, "-SelfTest") && !IsNativeCommand(args))
                {
                    MessageBox.Show(NativeLocalizationService.LocalizeDisplayText(BuildFatalStartupErrorText(ex)), NativeLocalizationService.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch
            {
            }
            return 1;
        }
    }

    private static bool HasArg(string[] args, string name)
    {
        foreach (string arg in args ?? new string[0])
        {
            if (string.Equals(arg, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsNativeCommand(string[] args)
    {
        foreach (string arg in args ?? new string[0])
        {
            if (!string.IsNullOrWhiteSpace(arg) && arg.StartsWith("--native-", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static int RunNativeShortcutCommand(string[] args)
    {
        string resultPath = GetArgValue(args, "--result");
        try
        {
            NativeShortcutApplyResult result = NativeShortcutService.Apply(
                GetArgValue(args, "--shortcut"),
                GetArgValue(args, "--image"),
                GetArgValue(args, "--icon-store"),
                !HasArg(args, "--no-refresh"),
                GetArgValue(args, "--backup-root"),
                GetArgValue(args, "--app-kind"),
                GetArgValue(args, "--risk-level"));
            WriteNativeCommandResult(resultPath, result.Output);
            Console.WriteLine(result.Output);
            return 0;
        }
        catch (Exception ex)
        {
            string error = "[ERROR] Native shortcut apply failed: " + ex.Message;
            WriteNativeCommandResult(resultPath, error);
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static int RunNativeShortcutRestoreCommand(string[] args)
    {
        string resultPath = GetArgValue(args, "--result");
        try
        {
            NativeShortcutRestoreResult result = NativeShortcutService.Restore(
                GetArgValue(args, "--shortcut"),
                GetArgValue(args, "--backup-root"),
                GetArgValue(args, "--backup-folder"),
                !HasArg(args, "--no-refresh"));
            WriteNativeCommandResult(resultPath, result.Output);
            Console.WriteLine(result.Output);
            return 0;
        }
        catch (Exception ex)
        {
            string error = "[ERROR] Native shortcut restore failed: " + ex.Message;
            WriteNativeCommandResult(resultPath, error);
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static int RunNativePwaApplyCommand(string[] args)
    {
        string resultPath = GetArgValue(args, "--result");
        try
        {
            NativePwaResult result = NativePwaService.Apply(
                GetArgValue(args, "--shortcut"),
                GetArgValue(args, "--image"),
                GetArgValue(args, "--icon-store"),
                !HasArg(args, "--no-refresh"));
            WriteNativeCommandResult(resultPath, result.Output);
            Console.WriteLine(result.Output);
            return 0;
        }
        catch (Exception ex)
        {
            string error = "[ERROR] Native PWA apply failed: " + ex.Message;
            WriteNativeCommandResult(resultPath, error);
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static int RunNativePwaRestoreCommand(string[] args)
    {
        string resultPath = GetArgValue(args, "--result");
        try
        {
            NativePwaResult result = NativePwaService.Restore(
                GetArgValue(args, "--shortcut"),
                GetArgValue(args, "--backup-folder"),
                !HasArg(args, "--no-refresh"));
            WriteNativeCommandResult(resultPath, result.Output);
            Console.WriteLine(result.Output);
            return 0;
        }
        catch (Exception ex)
        {
            string error = "[ERROR] Native PWA restore failed: " + ex.Message;
            WriteNativeCommandResult(resultPath, error);
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static int RunNativeExeApplyCommand(string[] args)
    {
        string resultPath = GetArgValue(args, "--result");
        try
        {
            NativeExeIconResult result = NativeExeIconService.Apply(
                GetArgValue(args, "--input"),
                GetArgValue(args, "--image"),
                GetArgValue(args, "--icon-store"),
                !HasArg(args, "--no-refresh"),
                HasArg(args, "--patch-runtime"),
                GetArgValue(args, "--scan-depth"));
            WriteNativeCommandResult(resultPath, result.Output);
            Console.WriteLine(result.Output);
            return 0;
        }
        catch (Exception ex)
        {
            string error = "[ERROR] Native EXE apply failed: " + ex.Message;
            WriteNativeCommandResult(resultPath, error);
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static int RunNativeExeRestoreCommand(string[] args)
    {
        string resultPath = GetArgValue(args, "--result");
        try
        {
            NativeExeIconResult result = NativeExeIconService.Restore(
                GetArgValue(args, "--input"),
                GetArgValue(args, "--backup-folder"),
                !HasArg(args, "--no-refresh"));
            WriteNativeCommandResult(resultPath, result.Output);
            Console.WriteLine(result.Output);
            return 0;
        }
        catch (Exception ex)
        {
            string error = "[ERROR] Native EXE restore failed: " + ex.Message;
            WriteNativeCommandResult(resultPath, error);
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static int RunNativeManagedReapplyCommand(string[] args)
    {
        string resultPath = GetArgValue(args, "--result");
        try
        {
            NativeManagedAppProfile profile = NativeManagedAppProfileService.FindById(GetArgValue(args, "--profile-id"));
            if (profile == null)
            {
                throw new InvalidOperationException("Managed app profile was not found.");
            }
            NativeManagedAppReapplyResult result = NativeManagedAppReapplyService.Reapply(profile);
            WriteNativeCommandResult(resultPath, result.Output);
            Console.WriteLine(result.Output);
            return 0;
        }
        catch (Exception ex)
        {
            string error = "[ERROR] Native managed-app reapply failed: " + ex.Message;
            WriteNativeCommandResult(resultPath, error);
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static int RunNativeDetectionCommand(string[] args)
    {
        string resultPath = GetArgValue(args, "--result");
        try
        {
            DetectionInfo info;
            string report;
            if (!NativeAppDetectionService.TryDetect(GetArgValue(args, "--input"), GetArgValue(args, "--scan-depth"), out info, out report))
            {
                throw new InvalidOperationException("Native detection could not classify this target.");
            }
            WriteNativeCommandResult(resultPath, report);
            Console.WriteLine(report);
            return 0;
        }
        catch (Exception ex)
        {
            string error = "[ERROR] Native detection failed: " + ex.Message;
            WriteNativeCommandResult(resultPath, error);
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static string GetArgValue(string[] args, string name)
    {
        for (int i = 0; i < (args == null ? 0 : args.Length - 1); i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }
        return null;
    }

    private static void WriteNativeCommandResult(string path, string text)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            File.WriteAllText(path, text ?? string.Empty, new UTF8Encoding(false));
        }
    }
}
