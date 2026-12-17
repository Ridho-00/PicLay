using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ImageOverlayApp;

public partial class MainWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;

    private const int HOTKEY_ID = 0x1001;
    private const int WM_HOTKEY = 0x0312;
    private const int WM_NCHITTEST = 0x0084;
    private const int WM_SIZING = 0x0214;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint VK_G = 0x47;

    private const int HTLEFT = 10;
    private const int HTRIGHT = 11;
    private const int HTTOP = 12;
    private const int HTTOPLEFT = 13;
    private const int HTTOPRIGHT = 14;
    private const int HTBOTTOM = 15;
    private const int HTBOTTOMLEFT = 16;
    private const int HTBOTTOMRIGHT = 17;

    private const int WMSZ_LEFT = 1;
    private const int WMSZ_RIGHT = 2;
    private const int WMSZ_TOP = 3;
    private const int WMSZ_TOPLEFT = 4;
    private const int WMSZ_TOPRIGHT = 5;
    private const int WMSZ_BOTTOM = 6;
    private const int WMSZ_BOTTOMLEFT = 7;
    private const int WMSZ_BOTTOMRIGHT = 8;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private static readonly string[] ImageExtensions =
        [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tiff", ".tif"];

    private static readonly HttpClient SharedHttpClient = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PicLay/1.0");
        return client;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private HwndSource? _hwndSource;
    private bool _hotkeyRegistered;
    private bool _isClickThrough;
    private double _imagePixelWidth;
    private double _imagePixelHeight;
    private double _savedControlBarHeight;
    private Window? _ghostExitPill;

    private bool HasImage => OverlayImage?.Source != null;

    private double CanvasWidth => Math.Max(1, OverlayHitBorder.ActualWidth > 0 ? OverlayHitBorder.ActualWidth : Width);
    private double CanvasHeight => Math.Max(1, OverlayHitBorder.ActualHeight > 0 ? OverlayHitBorder.ActualHeight : Height);

    private double CurrentScalePercent =>
        _imagePixelWidth > 0 ? Math.Round((CanvasWidth / _imagePixelWidth) * 100.0) : 100.0;

    public MainWindow()
    {
        InitializeComponent();
        ApplySurfaceTheme();
        UpdateOpacityLabel();
    }

    private void ApplySurfaceTheme()
    {
        bool isLight = IsWindowsLightTheme();
        Brush hostBg = new SolidColorBrush(isLight ? Color.FromRgb(245, 246, 248) : Color.FromRgb(32, 34, 38));
        Brush cardBg = new SolidColorBrush(isLight ? Color.FromRgb(255, 255, 255) : Color.FromRgb(43, 45, 50));
        Brush border = new SolidColorBrush(isLight ? Color.FromRgb(208, 213, 221) : Color.FromRgb(60, 64, 72));

        EmptyStateCard.Background = hostBg;
        EmptyStateCard.BorderBrush = border;
        DropzoneCard.Background = cardBg;
        DropzoneCard.BorderBrush = border;
        UrlCard.Background = cardBg;
        UrlCard.BorderBrush = border;
        ControlBarHost.Background = hostBg;
        ControlBarHost.BorderBrush = border;
        Resources["CaptionForegroundBrush"] = new SolidColorBrush(
            isLight ? Color.FromRgb(26, 26, 26) : Color.FromRgb(255, 255, 255));
    }

    private static bool IsWindowsLightTheme()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            object? value = key?.GetValue("AppsUseLightTheme");
            return value is int intVal ? intVal != 0 : true;
        }
        catch
        {
            return true;
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);

        _hotkeyRegistered = RegisterHotKey(hwnd, HOTKEY_ID, MOD_CONTROL | MOD_SHIFT, VK_G);
        ApplyClickThroughStyle();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
        {
            if (HasImage)
            {
                SetClickThrough(!_isClickThrough);
            }
            handled = true;
            return IntPtr.Zero;
        }

        if (msg == WM_NCHITTEST && !_isClickThrough && WindowState == WindowState.Normal)
        {
            int hit = HitTestResizeBorder(lParam);
            if (hit != 0)
            {
                handled = true;
                return new IntPtr(hit);
            }
        }

        if (msg == WM_SIZING && !_isClickThrough && HasImage &&
            ChkLockAspect.IsChecked == true && _imagePixelWidth > 0 && _imagePixelHeight > 0)
        {
            EnforceAspectRatioOnSizing(wParam.ToInt32(), lParam);
            handled = true;
            return new IntPtr(1);
        }

        return IntPtr.Zero;
    }

    private void EnforceAspectRatioOnSizing(int edge, IntPtr rectPtr)
    {
        RECT rect = Marshal.PtrToStructure<RECT>(rectPtr);
        DpiScale dpi = VisualTreeHelper.GetDpi(this);

        double chromeHeightPx = GetControlBarTotalHeight() * dpi.DpiScaleY;
        double minWidthPx = MinWidth * dpi.DpiScaleX;
        double minCanvasHeightPx = 60.0 * dpi.DpiScaleY;
        double aspect = _imagePixelWidth / _imagePixelHeight;

        int widthPx = rect.Right - rect.Left;
        int heightPx = rect.Bottom - rect.Top;

        if (edge is WMSZ_LEFT or WMSZ_RIGHT)
        {
            double clampedW = Math.Max(minWidthPx, widthPx);
            double newCanvasH = Math.Max(minCanvasHeightPx, clampedW / aspect);
            double newTotalH = newCanvasH + chromeHeightPx;

            if (edge == WMSZ_LEFT)
            {
                rect.Left = rect.Right - (int)Math.Round(clampedW);
            }
            else
            {
                rect.Right = rect.Left + (int)Math.Round(clampedW);
            }

            rect.Bottom = rect.Top + (int)Math.Round(newTotalH);
        }
        else
        {
            double canvasH = Math.Max(minCanvasHeightPx, heightPx - chromeHeightPx);
            double newW = canvasH * aspect;
            if (newW < minWidthPx)
            {
                newW = minWidthPx;
                canvasH = newW / aspect;
            }

            double newTotalH = canvasH + chromeHeightPx;

            if (edge is WMSZ_LEFT or WMSZ_TOPLEFT or WMSZ_BOTTOMLEFT)
            {
                rect.Left = rect.Right - (int)Math.Round(newW);
            }
            else
            {
                rect.Right = rect.Left + (int)Math.Round(newW);
            }

            if (edge is WMSZ_TOP or WMSZ_TOPLEFT or WMSZ_TOPRIGHT)
            {
                rect.Top = rect.Bottom - (int)Math.Round(newTotalH);
            }
            else
            {
                rect.Bottom = rect.Top + (int)Math.Round(newTotalH);
            }
        }

        Marshal.StructureToPtr(rect, rectPtr, false);
    }

    private int HitTestResizeBorder(IntPtr lParam)
    {
        int raw = lParam.ToInt32();
        int screenX = (short)(raw & 0xFFFF);
        int screenY = (short)((raw >> 16) & 0xFFFF);

        Point pt = PointFromScreen(new Point(screenX, screenY));
        const double grip = 6.0;

        bool left = pt.X <= grip;
        bool right = pt.X >= ActualWidth - grip;
        bool top = pt.Y <= grip;
        bool bottom = pt.Y >= ActualHeight - grip;

        if (top && left) return HTTOPLEFT;
        if (top && right) return HTTOPRIGHT;
        if (bottom && left) return HTBOTTOMLEFT;
        if (bottom && right) return HTBOTTOMRIGHT;
        if (left) return HTLEFT;
        if (right) return HTRIGHT;
        if (top) return HTTOP;
        if (bottom) return HTBOTTOM;

        return 0;
    }

    private void BtnOpen_Click(object sender, RoutedEventArgs e)
    {
        OpenFileDialogWithPicker();
    }

    private void OpenFileDialogWithPicker()
    {
        var openFileDialog = new OpenFileDialog
        {
            Title = "Pilih Gambar Referensi",
            Filter = "Image Files|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tiff;*.tif|All Files|*.*"
        };

        if (openFileDialog.ShowDialog() == true)
        {
            LoadImageFile(openFileDialog.FileName);
        }
    }

    private void LoadImageFile(string filePath)
    {
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(filePath, UriKind.Absolute);
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.Freeze();

            ApplyLoadedBitmap(bitmap);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Gagal memuat gambar:\n{ex.Message}", "Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void BtnLoadUrl_Click(object sender, RoutedEventArgs e)
    {
        await LoadImageFromUrlAsync();
    }

    private async void TxtUrl_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await LoadImageFromUrlAsync();
        }
    }

    private async Task LoadImageFromUrlAsync(string? overrideUrl = null)
    {
        string url = (overrideUrl ?? (HasImage ? TxtOverlayUrl.Text : TxtEmptyUrl.Text)).Trim();
        if (string.IsNullOrEmpty(url))
        {
            MessageBox.Show(this, "Masukkan link gambar terlebih dahulu.", "URL Kosong",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            MessageBox.Show(this, "URL tidak valid. Gunakan link http:// atau https://.", "URL Tidak Valid",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SetUrlButtonsLoading(true);
        try
        {
            using HttpResponseMessage response = await SharedHttpClient.GetAsync(uri);
            response.EnsureSuccessStatusCode();
            byte[] data = await response.Content.ReadAsByteArrayAsync();

            using var stream = new MemoryStream(data);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.StreamSource = stream;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.Freeze();

            TxtEmptyUrl.Text = url;
            TxtOverlayUrl.Text = url;
            UrlDrawer.Visibility = Visibility.Collapsed;
            ApplyLoadedBitmap(bitmap);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Gagal memuat gambar dari URL:\n{ex.Message}", "Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetUrlButtonsLoading(false);
        }
    }

    private void SetUrlButtonsLoading(bool loading)
    {
        BtnEmptyLoadUrl.IsEnabled = !loading;
        BtnOverlayLoadUrl.IsEnabled = !loading;
        BtnEmptyLoadUrl.Content = loading ? "Memuat..." : "Muat URL";
        BtnOverlayLoadUrl.Content = loading ? "Memuat..." : "Muat";
    }

    private void ApplyLoadedBitmap(BitmapSource bitmap)
    {
        OverlayImage.Source = bitmap;
        OverlayImage.Visibility = Visibility.Visible;
        OverlayImage.Opacity = SliderOpacity.Value;
        MenuToggleVisibility.Header = "Sembunyikan Foto";

        _imagePixelWidth = bitmap.PixelWidth;
        _imagePixelHeight = bitmap.PixelHeight;

        EmptyStateCard.Visibility = Visibility.Collapsed;
        OverlayContainer.Visibility = Visibility.Visible;

        UpdateLayout();
        ResetSize(oneToOne: false);
        SyncSizeToControls();
    }

    private void BtnToggleVisibility_Click(object sender, RoutedEventArgs e)
    {
        if (!HasImage) return;

        bool isVisible = OverlayImage.Visibility == Visibility.Visible;
        OverlayImage.Visibility = isVisible ? Visibility.Collapsed : Visibility.Visible;
        MenuToggleVisibility.Header = isVisible ? "Tampilkan Foto" : "Sembunyikan Foto";
    }

    private void BtnClear_Click(object sender, RoutedEventArgs e)
    {
        if (_isClickThrough)
        {
            SetClickThrough(false);
        }

        OverlayImage.Source = null;
        _imagePixelWidth = 0;
        _imagePixelHeight = 0;

        OverlayContainer.Visibility = Visibility.Collapsed;
        EmptyStateCard.Visibility = Visibility.Visible;

        MinWidth = 240;
        MinHeight = 140;
        Width = 460;
        Height = 370;
        SyncSizeToControls();
    }

    private void BtnToggleUrl_Click(object sender, RoutedEventArgs e)
    {
        UrlDrawer.Visibility = UrlDrawer.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;

        if (UrlDrawer.Visibility == Visibility.Visible)
        {
            TxtOverlayUrl.Focus();
        }
    }

    private void BtnMenu_Click(object sender, RoutedEventArgs e)
    {
        if (BtnMenu.ContextMenu != null)
        {
            BtnMenu.ContextMenu.PlacementTarget = BtnMenu;
            BtnMenu.ContextMenu.IsOpen = true;
        }
    }

    private void BtnToggleControls_Click(object sender, RoutedEventArgs e)
    {
        bool isExpanded = ControlDrawer.Visibility == Visibility.Visible;
        ControlDrawer.Visibility = isExpanded ? Visibility.Collapsed : Visibility.Visible;
        MenuToggleControls.Header = isExpanded ? "Tampilkan Pengaturan" : "Sembunyikan Pengaturan";
    }

    private void BtnQuickGhost_Click(object sender, RoutedEventArgs e)
    {
        SetClickThrough(true);
    }

    private void BtnMinimize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void BtnMaximizeRestore_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        string icon = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        BtnEmptyMaxRestore.Content = icon;
        BtnOverlayMaxRestore.Content = icon;
    }

    private void BtnCloseApp_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void SliderOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateOpacityLabel();
        if (OverlayImage != null)
        {
            OverlayImage.Opacity = Math.Clamp(SliderOpacity.Value, 0.05, 1.0);
        }
    }

    private void ChkLockAspect_Changed(object sender, RoutedEventArgs e)
    {
        if (HasImage && _imagePixelWidth > 0 && _imagePixelHeight > 0)
        {
            double aspect = _imagePixelWidth / _imagePixelHeight;
            SetCanvasDimensions(CanvasWidth, CanvasWidth / aspect);
            SyncSizeToControls();
        }
    }

    private void BtnApplySize_Click(object sender, RoutedEventArgs e)
    {
        ApplyCustomDimensions();
    }

    private void TxtDimension_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyCustomDimensions();
            e.Handled = true;
        }
    }

    private void ApplyCustomDimensions()
    {
        if (!HasImage) return;

        bool validW = double.TryParse(TxtWidth.Text, out double newW) && newW > 0;
        bool validH = double.TryParse(TxtHeight.Text, out double newH) && newH > 0;
        if (!validW || !validH)
        {
            MessageBox.Show(this, "Masukkan angka lebar dan tinggi yang valid (> 0).", "Ukuran Tidak Valid",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            SyncSizeToControls();
            return;
        }

        if (ChkLockAspect.IsChecked == true && _imagePixelWidth > 0 && _imagePixelHeight > 0)
        {
            double aspect = _imagePixelWidth / _imagePixelHeight;
            if (Math.Abs(newW - CanvasWidth) >= Math.Abs(newH - CanvasHeight))
            {
                newH = newW / aspect;
            }
            else
            {
                newW = newH * aspect;
            }
        }

        SetCanvasDimensions(newW, newH);
        SyncSizeToControls();
    }

    private void BtnResetFit_Click(object sender, RoutedEventArgs e)
    {
        ResetSize(oneToOne: false);
        SyncSizeToControls();
    }

    private void BtnOriginalSize_Click(object sender, RoutedEventArgs e)
    {
        ResetSize(oneToOne: true);
        SyncSizeToControls();
    }

    private void ResetSize(bool oneToOne)
    {
        if (_imagePixelWidth <= 0 || _imagePixelHeight <= 0)
        {
            return;
        }

        if (oneToOne)
        {
            SetCanvasDimensions(_imagePixelWidth, _imagePixelHeight);
            return;
        }

        double scale = Math.Min(1.0, Math.Min(760.0 / _imagePixelWidth, 520.0 / _imagePixelHeight));
        SetCanvasDimensions(_imagePixelWidth * scale, _imagePixelHeight * scale);
    }

    private void SetCanvasScalePercent(double percent)
    {
        if (_imagePixelWidth <= 0 || _imagePixelHeight <= 0) return;
        double factor = Math.Clamp(percent, 10.0, 300.0) / 100.0;
        SetCanvasDimensions(_imagePixelWidth * factor, _imagePixelHeight * factor);
    }

    private void SetCanvasDimensions(double canvasWidth, double canvasHeight)
    {
        double chromeHeight = GetControlBarTotalHeight();
        double w = Math.Max(MinWidth, Math.Round(canvasWidth));
        double h = (ChkLockAspect.IsChecked == true && _imagePixelWidth > 0 && _imagePixelHeight > 0)
            ? Math.Round(w / (_imagePixelWidth / _imagePixelHeight))
            : Math.Round(canvasHeight);

        Width = w;
        Height = Math.Max(MinHeight, h + chromeHeight);
    }

    private double GetControlBarTotalHeight()
    {
        if (ControlBarHost.Visibility != Visibility.Visible)
        {
            return 0;
        }

        double h = ControlBarHost.ActualHeight;
        if (h <= 0)
        {
            ControlBarHost.Measure(new Size(Width, double.PositiveInfinity));
            h = ControlBarHost.DesiredSize.Height;
        }

        return h + ControlBarHost.Margin.Bottom;
    }

    private void SetClickThrough(bool enable)
    {
        _isClickThrough = enable;
        ApplyClickThroughStyle();
    }

    private void ApplyClickThroughStyle()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            nint exStyle = GetExtendedStyle(hwnd);
            if (_isClickThrough)
            {
                SetExtendedStyle(hwnd, exStyle | WS_EX_TRANSPARENT);
            }
            else
            {
                SetExtendedStyle(hwnd, exStyle & ~WS_EX_TRANSPARENT);
            }
        }

        if (_isClickThrough)
        {
            _savedControlBarHeight = GetControlBarTotalHeight();
            ResizeMode = ResizeMode.NoResize;
            OverlayHitBorder.BorderThickness = new Thickness(0);
            ControlBarHost.Visibility = Visibility.Collapsed;

            if (HasImage && _savedControlBarHeight > 0)
            {
                MinHeight = 60;
                MinWidth = 60;
                Top += _savedControlBarHeight;
                Height = Math.Max(MinHeight, Height - _savedControlBarHeight);
            }

            if (HasImage)
            {
                ShowGhostExitPill();
            }
        }
        else
        {
            HideGhostExitPill();
            ResizeMode = ResizeMode.CanResize;
            OverlayHitBorder.BorderThickness = new Thickness(1.5);
            ControlBarHost.Visibility = Visibility.Visible;

            if (HasImage && _savedControlBarHeight > 0)
            {
                MinWidth = 240;
                MinHeight = 140;
                Top = Math.Max(0, Top - _savedControlBarHeight);
                Height += _savedControlBarHeight;
                _savedControlBarHeight = 0;
            }
        }
    }

    private void ShowGhostExitPill()
    {
        if (_ghostExitPill == null)
        {
            var btn = new Button
            {
                Content = "Matikan Ghost",
                FontFamily = new FontFamily("Segoe UI Variable, Segoe UI"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromRgb(0, 120, 212)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0, 168, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 5, 10, 5),
                Cursor = Cursors.Hand
            };
            btn.Click += (_, _) => SetClickThrough(false);

            _ghostExitPill = new Window
            {
                Title = "Ghost Mode Toggle",
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                Topmost = true,
                ShowInTaskbar = false,
                ResizeMode = ResizeMode.NoResize,
                SizeToContent = SizeToContent.WidthAndHeight,
                Content = btn
            };
        }

        _ghostExitPill.Show();
        PositionGhostExitPill();
    }

    private void PositionGhostExitPill()
    {
        if (_ghostExitPill == null || !_ghostExitPill.IsVisible)
        {
            return;
        }

        double pillW = _ghostExitPill.ActualWidth > 0 ? _ghostExitPill.ActualWidth : 110;
        double targetLeft = Left + Width - pillW - 6;
        double targetTop = Top + 6;

        _ghostExitPill.Left = Math.Max(0, targetLeft);
        _ghostExitPill.Top = Math.Max(0, targetTop);
    }

    private void HideGhostExitPill()
    {
        _ghostExitPill?.Hide();
    }

    private static nint GetExtendedStyle(IntPtr hwnd)
    {
        return IntPtr.Size == 8
            ? GetWindowLongPtr64(hwnd, GWL_EXSTYLE)
            : GetWindowLong32(hwnd, GWL_EXSTYLE);
    }

    private static void SetExtendedStyle(IntPtr hwnd, nint newStyle)
    {
        if (IntPtr.Size == 8)
        {
            SetWindowLongPtr64(hwnd, GWL_EXSTYLE, newStyle);
        }
        else
        {
            SetWindowLong32(hwnd, GWL_EXSTYLE, (int)newStyle);
        }
    }

    private void DragArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_isClickThrough)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            BtnMaximizeRestore_Click(sender, e);
            return;
        }

        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private async void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_isClickThrough)
        {
            return;
        }

        if (e.Key == Key.O && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            e.Handled = true;
            OpenFileDialogWithPicker();
            return;
        }

        if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) != 0 && Keyboard.FocusedElement is not TextBox)
        {
            e.Handled = true;
            await TryPasteFromClipboardAsync();
            return;
        }

        if (!HasImage || Keyboard.FocusedElement is TextBox)
        {
            return;
        }

        double step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10 : 1;
        switch (e.Key)
        {
            case Key.Left:
                Left -= step;
                e.Handled = true;
                break;
            case Key.Right:
                Left += step;
                e.Handled = true;
                break;
            case Key.Up:
                Top -= step;
                e.Handled = true;
                break;
            case Key.Down:
                Top += step;
                e.Handled = true;
                break;
        }
    }

    private async Task TryPasteFromClipboardAsync()
    {
        if (Clipboard.ContainsImage())
        {
            BitmapSource? image = Clipboard.GetImage();
            if (image != null)
            {
                image.Freeze();
                ApplyLoadedBitmap(image);
            }
            return;
        }

        if (Clipboard.ContainsFileDropList())
        {
            var files = Clipboard.GetFileDropList();
            if (files.Count > 0 && files[0] is string path &&
                ImageExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            {
                LoadImageFile(path);
                return;
            }
        }

        if (Clipboard.ContainsText())
        {
            string text = Clipboard.GetText().Trim();
            if (Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                await LoadImageFromUrlAsync(text);
            }
        }
    }

    private void MainWindow_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_isClickThrough || !HasImage)
        {
            return;
        }

        double delta = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10 : 5;
        double nextPercent = Math.Clamp(CurrentScalePercent + (e.Delta > 0 ? delta : -delta), 10.0, 300.0);
        SetCanvasScalePercent(nextPercent);
        e.Handled = true;
    }

    private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (HasImage)
        {
            SyncSizeToControls();
            PositionGhostExitPill();
        }
    }

    private void MainWindow_LocationChanged(object? sender, EventArgs e)
    {
        PositionGhostExitPill();
    }

    private void MainWindow_PreviewDragOver(object sender, DragEventArgs e)
    {
        e.Effects = !_isClickThrough && TryGetDroppedImagePath(e.Data, out _)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void MainWindow_Drop(object sender, DragEventArgs e)
    {
        if (!_isClickThrough && TryGetDroppedImagePath(e.Data, out string? filePath) && filePath != null)
        {
            LoadImageFile(filePath);
        }
    }

    private static bool TryGetDroppedImagePath(IDataObject data, out string? filePath)
    {
        filePath = null;
        if (!data.GetDataPresent(DataFormats.FileDrop))
        {
            return false;
        }

        if (data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0)
        {
            return false;
        }

        string candidate = files[0];
        string ext = Path.GetExtension(candidate);
        if (!ImageExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        filePath = candidate;
        return true;
    }

    private void UpdateOpacityLabel()
    {
        if (TxtOpacityPercent != null && SliderOpacity != null)
        {
            TxtOpacityPercent.Text = $"{Math.Round(SliderOpacity.Value * 100)}%";
        }
    }

    private void SyncSizeToControls()
    {
        if (TxtSizeInfo == null || TxtWidth == null || TxtHeight == null)
        {
            return;
        }

        if (!HasImage)
        {
            TxtSizeInfo.Text = "-";
            TxtWidth.Text = string.Empty;
            TxtHeight.Text = string.Empty;
            return;
        }

        int w = (int)Math.Round(CanvasWidth);
        int h = (int)Math.Round(CanvasHeight);
        TxtSizeInfo.Text = $"{CurrentScalePercent}% ({w}×{h})";
        TxtWidth.Text = w.ToString();
        TxtHeight.Text = h.ToString();
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _ghostExitPill?.Close();

        if (_hotkeyRegistered)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            UnregisterHotKey(hwnd, HOTKEY_ID);
            _hotkeyRegistered = false;
        }

        _hwndSource?.RemoveHook(WndProc);
    }
}
