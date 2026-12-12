using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace VNotch.Controls;

/// <summary>
/// Magnified pixel eyedropper overlay sampling under the Win32 cursor and returning #RRGGBB.
/// </summary>
public sealed partial class EyedropperLoupeWindow : Window
{
    private const int SampleGridSize = 11;
    private const uint Srccopy = 0x00CC0020;
    private const uint CaptureBlt = 0x40000000;
    private const uint DibRgbColors = 0;

    private readonly Action<string?> _onCompleted;
    private readonly DispatcherTimer _sampleTimer;
    private readonly WriteableBitmap _loupeBitmap;
    private readonly SolidColorBrush _swatchBrush = new(Colors.White);
    private readonly int[] _pixelBuffer = new int[SampleGridSize * SampleGridSize];
    private string _currentHex = "#FFFFFF";
    private bool _finished;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader bmiHeader;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out NativePoint pt);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetDC(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateCompatibleDC(IntPtr hdc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(IntPtr hdc);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateCompatibleBitmap(IntPtr hdc, int cx, int cy);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr SelectObject(IntPtr hdc, IntPtr h);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(IntPtr ho);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BitBlt(
        IntPtr hdc,
        int x,
        int y,
        int cx,
        int cy,
        IntPtr hdcSrc,
        int x1,
        int y1,
        uint rop);

    [LibraryImport("gdi32.dll")]
    private static unsafe partial int GetDIBits(
        IntPtr hdc,
        IntPtr hbm,
        uint start,
        uint cLines,
        int* lpvBits,
        ref BitmapInfo lpbmi,
        uint usage);

    public EyedropperLoupeWindow(Action<string?> onCompleted)
    {
        ArgumentNullException.ThrowIfNull(onCompleted);
        _onCompleted = onCompleted;
        InitializeComponent();

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        _loupeBitmap = new WriteableBitmap(SampleGridSize, SampleGridSize, 96, 96, PixelFormats.Bgr32, null);
        LoupeImageBrush.ImageSource = _loupeBitmap;
        ColorSwatch.Background = _swatchBrush;

        _sampleTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _sampleTimer.Tick += (_, _) => UpdateSampleAtCursor();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        UpdateSampleAtCursor();
        _sampleTimer.Start();
        Activate();
        Focus();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        e.Handled = true;
        UpdateSampleAtCursor();
        Finish(_currentHex);
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        e.Handled = true;
        Finish(null);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Finish(null);
        }
        else if (e.Key == Key.Enter || e.Key == Key.Space)
        {
            e.Handled = true;
            Finish(_currentHex);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _sampleTimer.Stop();
        base.OnClosed(e);
        if (!_finished)
        {
            _finished = true;
            _onCompleted(null);
        }
    }

    private void Finish(string? hex)
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        _sampleTimer.Stop();
        try
        {
            Close();
        }
        finally
        {
            _onCompleted(hex);
        }
    }

    private void UpdateSampleAtCursor()
    {
        if (!GetCursorPos(out var pt))
        {
            return;
        }

        int half = SampleGridSize / 2;
        if (CaptureRegion(pt.X - half, pt.Y - half))
        {
            _loupeBitmap.WritePixels(
                new Int32Rect(0, 0, SampleGridSize, SampleGridSize),
                _pixelBuffer,
                SampleGridSize * 4,
                0);

            int centerPixel = _pixelBuffer[half * SampleGridSize + half];
            byte r = (byte)((centerPixel >> 16) & 0xFF);
            byte g = (byte)((centerPixel >> 8) & 0xFF);
            byte b = (byte)(centerPixel & 0xFF);
            _currentHex = $"#{r:X2}{g:X2}{b:X2}";
            HexLabel.Text = _currentHex;
            _swatchBrush.Color = Color.FromRgb(r, g, b);
        }

        Point dip = PointFromScreen(new Point(pt.X, pt.Y));
        double cardX = dip.X + 20;
        double cardY = dip.Y + 20;
        if (cardX + LoupeCard.Width > ActualWidth - 8)
        {
            cardX = dip.X - LoupeCard.Width - 20;
        }
        if (cardY + LoupeCard.Height > ActualHeight - 8)
        {
            cardY = dip.Y - LoupeCard.Height - 20;
        }

        Canvas.SetLeft(LoupeCard, Math.Max(4, cardX));
        Canvas.SetTop(LoupeCard, Math.Max(4, cardY));
        if (LoupeCard.Visibility != Visibility.Visible)
        {
            LoupeCard.Visibility = Visibility.Visible;
        }
    }

    private unsafe bool CaptureRegion(int screenX, int screenY)
    {
        IntPtr screenDc = IntPtr.Zero;
        IntPtr memDc = IntPtr.Zero;
        IntPtr bitmap = IntPtr.Zero;
        IntPtr prevBitmap = IntPtr.Zero;
        try
        {
            screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return false;
            memDc = CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero) return false;
            bitmap = CreateCompatibleBitmap(screenDc, SampleGridSize, SampleGridSize);
            if (bitmap == IntPtr.Zero) return false;
            prevBitmap = SelectObject(memDc, bitmap);
            if (!BitBlt(memDc, 0, 0, SampleGridSize, SampleGridSize, screenDc, screenX, screenY, Srccopy | CaptureBlt))
            {
                return false;
            }

            var bi = new BitmapInfo
            {
                bmiHeader = new BitmapInfoHeader
                {
                    biSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                    biWidth = SampleGridSize,
                    biHeight = -SampleGridSize,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0
                }
            };
            fixed (int* bufPtr = _pixelBuffer)
            {
                int scanlines = GetDIBits(memDc, bitmap, 0, SampleGridSize, bufPtr, ref bi, DibRgbColors);
                return scanlines == SampleGridSize;
            }
        }
        finally
        {
            if (prevBitmap != IntPtr.Zero && memDc != IntPtr.Zero)
            {
                SelectObject(memDc, prevBitmap);
            }
            if (bitmap != IntPtr.Zero)
            {
                DeleteObject(bitmap);
            }
            if (memDc != IntPtr.Zero)
            {
                DeleteDC(memDc);
            }
            if (screenDc != IntPtr.Zero)
            {
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }
    }
}
