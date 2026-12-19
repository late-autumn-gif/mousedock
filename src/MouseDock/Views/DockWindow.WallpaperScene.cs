using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MouseDock.Services;

namespace MouseDock.Views;

public partial class DockWindow
{
    private DispatcherTimer _sceneFrames;
    private CancellationTokenSource _sceneOpening;
    private WallpaperEngineSource.SceneWindow _sceneWindow;
    private WallpaperWindowCapture _sceneCapture;
    private ImageDrawing _wallpaperSceneDrawing;
    private int _sceneWidth, _sceneFramesReceived;
    private long _sceneLastFrame, _sceneFirstChange;
    private string _sceneFailedPath;
    private long _sceneRetryAfter;
    private int _sceneFailures;

    private bool WantsScene => WallpaperVisible && (App.Settings.DockWallpaperLiveScene ||
        (App.Settings.DockFollowWallpaperEngine && string.IsNullOrEmpty(_wallpaperSelection)));

    internal static bool SceneTimedOut(long now, long lastFrame, int frames, long changedAt, bool animated) =>
        now - lastFrame > (frames < 2 ? 15_000 : 4_000) ||
        (frames >= 2 && animated && changedAt > 0 && now - changedAt > 12_000);

    private void RetrySceneLater(string path)
    {
        _sceneFailedPath = path;
        _sceneRetryAfter = Environment.TickCount64 + Math.Min(30_000, 1500L << Math.Min(5, _sceneFailures++));
    }

    private void InitializeScenePlayback()
    {
        _sceneFrames = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
        _sceneFrames.Tick += (_, _) => PaintSceneFrame();
    }

    private void UpdateScenePlayback()
    {
        if (!WantsScene || _wallpaperContent?.Scene is not { } path || _sceneOpening != null ||
            (path == _sceneFailedPath && Environment.TickCount64 < _sceneRetryAfter)) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        double pixelWidth = Math.Max(ActualWidth * dpi.DpiScaleX, ActualHeight * dpi.DpiScaleY * 16 / 9);
        int width = (int)Math.Clamp(Math.Ceiling(pixelWidth / 160) * 160, 1920, 2560);
        if (_sceneCapture != null)
        {
            // Wait until a material DPI or size change before rebuilding the renderer.
            if (width <= _sceneWidth * 1.25 && width >= _sceneWidth * .60) return;
            StopScenePlayback();
        }
        _ = StartScenePlaybackAsync(path, width);
    }

    private async Task StartScenePlaybackAsync(string path, int width)
    {
        using var request = new CancellationTokenSource();
        _sceneOpening = request;
        WallpaperEngineSource.SceneWindow window = null;
        try
        {
            window = await Task.Run(() => WallpaperEngineSource.OpenSceneAsync(path, width, width * 9 / 16, request.Token),
                request.Token);
            if (request.IsCancellationRequested || !WantsScene || path != _wallpaperContent?.Scene) return;
            if (window == null)
            {
                System.Diagnostics.Trace.WriteLine("Wallpaper scene: no dedicated window was available.");
                RetrySceneLater(path);
                return;
            }
            _sceneCapture = new WallpaperWindowCapture(window.Handle);
            _sceneWindow = window;
            window = null;
            _sceneWidth = width;
            _sceneFramesReceived = 0;
            _sceneFirstChange = 0;
            _sceneLastFrame = Environment.TickCount64;
            _sceneFailedPath = null;
            _sceneFrames.Start();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) when (error is COMException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            System.Diagnostics.Trace.WriteLine($"Wallpaper scene startup failed: 0x{error.HResult:X8}.");
            RetrySceneLater(path);
        }
        finally
        {
            window?.Dispose();
            if (ReferenceEquals(_sceneOpening, request)) _sceneOpening = null;
            if (request.IsCancellationRequested) UpdateScenePlayback();
        }
    }

    private void PaintSceneFrame()
    {
        if (_sceneCapture == null || !WantsScene) return;
        try
        {
            var frame = _sceneCapture.CopyLatestFrame();
            var sample = _sceneCapture.Sample;
            long now = Environment.TickCount64;
            if (frame != null)
            {
                _sceneLastFrame = now;
                if (_sceneFramesReceived++ == 0) _sceneFirstChange = sample.ChangedAt;
            }
            // 即使捕获端完全停发也要检查。先恢复预览，保留专用窗口等待真实画面继续变化。
            if (_sceneFramesReceived >= 2)
                PresentSceneFrame(frame, now, sample.ChangedAt, _sceneFirstChange);
            if (sample.ChangedAt - _sceneFirstChange > 15000 && now - sample.ChangedAt <= 1000)
                _sceneFailures = 0;
            if (SceneTimedOut(now, _sceneLastFrame, _sceneFramesReceived, sample.ChangedAt,
                _wallpaperContent?.Animation != null || sample.ChangedAt != _sceneFirstChange))
            {
                System.Diagnostics.Trace.WriteLine("Wallpaper scene: frame delivery timed out.");
                FallBackToScenePreview();
            }
        }
        catch (Exception error) when (error is COMException or InvalidOperationException or ArgumentException)
        {
            System.Diagnostics.Trace.WriteLine($"Wallpaper scene capture failed: 0x{error.HResult:X8}.");
            FallBackToScenePreview();
        }
    }

    internal bool PresentSceneFrame(BitmapSource frame, long now, long changedAt, long firstChange)
    {
        // 有动态预览时，首张静止帧和不断重发的旧画面都不能抢占预览。
        if (_wallpaperContent?.Animation != null && (changedAt == firstChange || now - changedAt > 1000))
        {
            if (_wallpaperSceneDrawing != null)
            {
                _wallpaperSceneDrawing = null;
                _wallpaperFrameDue = 0;
                PaintWallpaper();
            }
        }
        else if (frame != null && !ReferenceEquals(_wallpaperSceneDrawing?.ImageSource, frame))
        {
            _wallpaperSceneDrawing = new ImageDrawing(frame, new Rect(0, 0, frame.PixelWidth, frame.PixelHeight));
            PaintWallpaper();
        }
        return _wallpaperSceneDrawing != null;
    }

    private void FallBackToScenePreview()
    {
        StopScenePlayback();
        RetrySceneLater(_wallpaperContent?.Scene);
    }

    private void StopScenePlayback()
    {
        _sceneOpening?.Cancel();
        _sceneFrames.Stop();
        _sceneCapture?.Dispose();
        _sceneWindow?.Dispose();
        _sceneCapture = null;
        _sceneWindow = null;
        if (_wallpaperSceneDrawing == null) return;
        _wallpaperSceneDrawing = null;
        PaintWallpaper();
    }
}
