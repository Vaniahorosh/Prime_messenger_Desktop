using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using PrimeDesktop.Services;

namespace PrimeDesktop.Views;

public partial class PhotoEditorWindow : Window
{
    private readonly string _sourcePath;
    private BitmapSource? _baseBitmap;
    private BitmapSource? _originalBitmap;
    private int _rotationAngle = 0;
    private bool _flipH = false;
    private bool _flipV = false;
    private string _activeFilter = "none";

    private readonly Stack<Stroke> _redoStrokes = new();
    private Color _activeColor = (Color)ColorConverter.ConvertFromString("#4D9FFF");

    // Interactive Crop state
    private bool _isCropMode = false;
    private bool _isDraggingCrop = false;
    private Point _cropStart;
    private Rect _cropRectDisplay;

    // Text overlay drag state
    private UIElement? _draggedTextElement;
    private Point _dragTextOffset;

    public string? ResultFilePath { get; private set; }

    public PhotoEditorWindow(string imagePath, bool avatarMode = false)
    {
        InitializeComponent();
        _sourcePath = imagePath;
        StateChanged += Window_StateChanged;
        SizeChanged += (_, _) => UpdateAdaptiveEditorLayout(ActualWidth);
        Loaded += OnWindowLoaded;
        PreviewKeyDown += Window_PreviewKeyDown;
        Closed += (s, e) =>
        {
            _baseBitmap = null;
            _originalBitmap = null;
            if (TargetImage != null) TargetImage.Source = null;
            DrawingCanvas?.Strokes?.Clear();
            _redoStrokes.Clear();
        };
        PrimeAnimationService.HookBrandTransitions(this, RootEditorGrid);
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (IconMaximize == null || IconRestore == null || BtnMaximize == null) return;
        if (WindowState == WindowState.Maximized)
        {
            IconMaximize.Visibility = Visibility.Collapsed;
            IconRestore.Visibility = Visibility.Visible;
            BtnMaximize.ToolTip = "Восстановить";
        }
        else
        {
            IconMaximize.Visibility = Visibility.Visible;
            IconRestore.Visibility = Visibility.Collapsed;
            BtnMaximize.ToolTip = "Развернуть";
        }
    }

    private void UpdateAdaptiveEditorLayout(double width)
    {
        if (ColEditorTools == null || RowEditorTools == null || EditorToolsBorder == null) return;
        bool isCompact = width < 680;
        if (isCompact)
        {
            ColEditorTools.Width = new GridLength(0);
            RowEditorTools.Height = new GridLength(250);
            Grid.SetColumn(EditorToolsBorder, 0);
            Grid.SetRow(EditorToolsBorder, 1);
            EditorToolsBorder.BorderThickness = new Thickness(0, 1, 0, 0);
            if (TxtEditorHeaderSubtitle != null) TxtEditorHeaderSubtitle.Visibility = Visibility.Collapsed;
        }
        else
        {
            ColEditorTools.Width = new GridLength(300);
            RowEditorTools.Height = new GridLength(0);
            Grid.SetColumn(EditorToolsBorder, 1);
            Grid.SetRow(EditorToolsBorder, 0);
            EditorToolsBorder.BorderThickness = new Thickness(1, 0, 0, 0);
            if (TxtEditorHeaderSubtitle != null) TxtEditorHeaderSubtitle.Visibility = Visibility.Visible;
        }
    }

    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void BtnMaximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_isCropMode)
            {
                ToggleCropMode(false);
                e.Handled = true;
            }
            else
            {
                BtnCancel_Click(this, new RoutedEventArgs());
            }
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z)
        {
            BtnUndo_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Y)
        {
            BtnRedo_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            Title = "Редактор фото - Prime Desktop";
            TxtEditorHeaderTitle.Text = "Фоторедактор Prime";
            TxtEditorHeaderSubtitle.Text = "v0.4 Patch 1";
            BtnApply.Content = "Применить и отправить";
            BtnSaveDisk.Visibility = Visibility.Visible;

            var uri = new Uri(_sourcePath);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = uri;
            bmp.EndInit();
            bmp.Freeze();

            _baseBitmap = bmp;
            _originalBitmap = bmp;
            ApplyTransformsAndFilters();

            DrawingCanvas.DefaultDrawingAttributes.Color = _activeColor;
            DrawingCanvas.DefaultDrawingAttributes.Width = 4;
            DrawingCanvas.DefaultDrawingAttributes.Height = 4;
            DrawingCanvas.DefaultDrawingAttributes.FitToCurve = true;
        }
        catch (Exception ex)
        {
            PrimeDialogWindow.Alert("Ошибка", $"Не удалось загрузить изображение: {ex.Message}", "Понятно", owner: this);
            Close();
        }
    }

    private void ApplyTransformsAndFilters()
    {
        if (_originalBitmap == null) return;

        // 1. Geometric transforms
        var transformGroup = new TransformGroup();
        if (_rotationAngle != 0)
        {
            transformGroup.Children.Add(new RotateTransform(_rotationAngle));
        }
        if (_flipH || _flipV)
        {
            transformGroup.Children.Add(new ScaleTransform(_flipH ? -1 : 1, _flipV ? -1 : 1));
        }

        BitmapSource transformed = _originalBitmap;
        if (transformGroup.Children.Count > 0)
        {
            transformed = new TransformedBitmap(_originalBitmap, transformGroup);
            transformed.Freeze();
        }

        // 2. Color adjustments & filters
        int b = (int)(SliderBrightness?.Value ?? 0);
        int c = (int)(SliderContrast?.Value ?? 0);
        int s = (int)(SliderSaturation?.Value ?? 0);
        int temp = (int)(SliderTemperature?.Value ?? 0);
        int vig = (int)(SliderVignette?.Value ?? 0);

        if (b != 0 || c != 0 || s != 0 || temp != 0 || vig != 0 || _activeFilter != "none")
        {
            transformed = AdjustImagePixels(transformed, b, c, s, temp, vig, _activeFilter);
        }

        TargetImage.Source = transformed;
        if (TxtImageDimensions != null)
        {
            TxtImageDimensions.Text = $"{transformed.PixelWidth} × {transformed.PixelHeight} px";
        }

        CanvasContainer.Width = double.NaN;
        CanvasContainer.Height = double.NaN;
    }

    private static BitmapSource AdjustImagePixels(
        BitmapSource source,
        int brightness,
        int contrast,
        int saturation,
        int temperature,
        int vignette,
        string filterMode)
    {
        try
        {
            var formatConverted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int width = formatConverted.PixelWidth;
            int height = formatConverted.PixelHeight;
            int stride = width * 4;
            byte[] pixels = new byte[stride * height];
            formatConverted.CopyPixels(pixels, stride, 0);

            float bOffset = brightness * 1.28f;
            float cFactor = (contrast >= 0) ? (1f + contrast / 50f) : (1f + contrast / 100f);
            float sFactor = 1f + saturation / 100f;
            float tempShift = temperature * 0.45f;
            float vigStrength = vignette / 100f;
            float halfW = width * 0.5f;
            float halfH = height * 0.5f;
            float maxDistSq = halfW * halfW + halfH * halfH;

            for (int y = 0; y < height; y++)
            {
                float dy = y - halfH;
                int rowOffset = y * stride;

                for (int x = 0; x < width; x++)
                {
                    int i = rowOffset + x * 4;
                    float bf = pixels[i];
                    float gf = pixels[i + 1];
                    float rf = pixels[i + 2];

                    // Preset filter pass
                    if (filterMode == "bw")
                    {
                        float g = 0.299f * rf + 0.587f * gf + 0.114f * bf;
                        rf = gf = bf = g;
                    }
                    else if (filterMode == "sepia")
                    {
                        float nr = rf * 0.393f + gf * 0.769f + bf * 0.189f;
                        float ng = rf * 0.349f + gf * 0.686f + bf * 0.168f;
                        float nb = rf * 0.272f + gf * 0.534f + bf * 0.131f;
                        rf = nr; gf = ng; bf = nb;
                    }
                    else if (filterMode == "warm")
                    {
                        rf += 18f;
                        gf += 6f;
                        bf -= 14f;
                    }
                    else if (filterMode == "cool")
                    {
                        rf -= 14f;
                        gf += 4f;
                        bf += 20f;
                    }
                    else if (filterMode == "vivid")
                    {
                        float gray = 0.299f * rf + 0.587f * gf + 0.114f * bf;
                        rf = (gray + (rf - gray) * 1.35f - 128f) * 1.12f + 128f;
                        gf = (gray + (gf - gray) * 1.35f - 128f) * 1.12f + 128f;
                        bf = (gray + (bf - gray) * 1.35f - 128f) * 1.12f + 128f;
                    }

                    // Brightness, contrast, temperature
                    rf = (rf - 128f) * cFactor + 128f + bOffset + tempShift;
                    gf = (gf - 128f) * cFactor + 128f + bOffset + tempShift * 0.2f;
                    bf = (bf - 128f) * cFactor + 128f + bOffset - tempShift;

                    if (saturation != 0)
                    {
                        float gray = 0.299f * rf + 0.587f * gf + 0.114f * bf;
                        rf = gray + (rf - gray) * sFactor;
                        gf = gray + (gf - gray) * sFactor;
                        bf = gray + (bf - gray) * sFactor;
                    }

                    if (vignette > 0 && maxDistSq > 0)
                    {
                        float dx = x - halfW;
                        float normDist = (dx * dx + dy * dy) / maxDistSq;
                        float darken = 1f - vigStrength * normDist * 0.85f;
                        if (darken < 0.15f) darken = 0.15f;
                        rf *= darken;
                        gf *= darken;
                        bf *= darken;
                    }

                    pixels[i] = (byte)Math.Clamp(bf, 0f, 255f);
                    pixels[i + 1] = (byte)Math.Clamp(gf, 0f, 255f);
                    pixels[i + 2] = (byte)Math.Clamp(rf, 0f, 255f);
                }
            }

            var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
            result.Freeze();
            return result;
        }
        catch
        {
            return source;
        }
    }

    private void PresetFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag)
        {
            _activeFilter = tag;
            ApplyTransformsAndFilters();
        }
    }

    private void BtnAutoEnhance_Click(object sender, RoutedEventArgs e)
    {
        _activeFilter = "none";
        if (SliderBrightness != null) SliderBrightness.Value = 8;
        if (SliderContrast != null) SliderContrast.Value = 18;
        if (SliderSaturation != null) SliderSaturation.Value = 16;
        if (SliderTemperature != null) SliderTemperature.Value = 4;
        ApplyTransformsAndFilters();
    }

    private void BtnRotateCW_Click(object sender, RoutedEventArgs e)
    {
        _rotationAngle = (_rotationAngle + 90) % 360;
        ApplyTransformsAndFilters();
    }

    private void BtnRotateCCW_Click(object sender, RoutedEventArgs e)
    {
        _rotationAngle = (_rotationAngle - 90 + 360) % 360;
        ApplyTransformsAndFilters();
    }

    private void BtnFlipH_Click(object sender, RoutedEventArgs e)
    {
        _flipH = !_flipH;
        ApplyTransformsAndFilters();
    }

    private void BtnFlipV_Click(object sender, RoutedEventArgs e)
    {
        _flipV = !_flipV;
        ApplyTransformsAndFilters();
    }

    private void BtnToggleCrop_Click(object sender, RoutedEventArgs e) => ToggleCropMode(!_isCropMode);

    private void ToggleCropMode(bool enable)
    {
        _isCropMode = enable;
        CropOverlayCanvas.Visibility = enable ? Visibility.Visible : Visibility.Collapsed;
        CropRatioPanel.Visibility = enable ? Visibility.Visible : Visibility.Collapsed;
        BtnApplyCrop.Visibility = enable ? Visibility.Visible : Visibility.Collapsed;
        TxtCropToggle.Text = enable ? "Отменить обрезку" : "Обрезка";
        CropSelectionBox.Visibility = Visibility.Collapsed;
        _cropRectDisplay = Rect.Empty;
    }

    private void CropRatio_Checked(object sender, RoutedEventArgs e)
    {
        if (!_isCropMode || _cropRectDisplay.IsEmpty) return;
        UpdateCropBox(_cropStart, new Point(_cropStart.X + _cropRectDisplay.Width, _cropStart.Y + _cropRectDisplay.Height));
    }

    private void CropCanvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _isDraggingCrop = true;
        _cropStart = e.GetPosition(CropOverlayCanvas);
        CropOverlayCanvas.CaptureMouse();
        CropSelectionBox.Visibility = Visibility.Visible;
        UpdateCropBox(_cropStart, _cropStart);
    }

    private void CropCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingCrop) return;
        UpdateCropBox(_cropStart, e.GetPosition(CropOverlayCanvas));
    }

    private void CropCanvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingCrop) return;
        _isDraggingCrop = false;
        CropOverlayCanvas.ReleaseMouseCapture();
        UpdateCropBox(_cropStart, e.GetPosition(CropOverlayCanvas));
    }

    private void UpdateCropBox(Point start, Point current)
    {
        double w = CropOverlayCanvas.ActualWidth;
        double h = CropOverlayCanvas.ActualHeight;
        double cx = Math.Clamp(current.X, 0, w);
        double cy = Math.Clamp(current.Y, 0, h);

        double dx = cx - start.X;
        double dy = cy - start.Y;

        double targetRatio = 0;
        if (RadioRatio11?.IsChecked == true) targetRatio = 1.0;
        else if (RadioRatio43?.IsChecked == true) targetRatio = 4.0 / 3.0;
        else if (RadioRatio169?.IsChecked == true) targetRatio = 16.0 / 9.0;

        if (targetRatio > 0 && Math.Abs(dx) > 2)
        {
            double absH = Math.Abs(dx) / targetRatio;
            dy = dy >= 0 ? absH : -absH;
        }

        double x1 = Math.Clamp(Math.Min(start.X, start.X + dx), 0, w);
        double y1 = Math.Clamp(Math.Min(start.Y, start.Y + dy), 0, h);
        double x2 = Math.Clamp(Math.Max(start.X, start.X + dx), 0, w);
        double y2 = Math.Clamp(Math.Max(start.Y, start.Y + dy), 0, h);

        _cropRectDisplay = new Rect(x1, y1, Math.Max(1, x2 - x1), Math.Max(1, y2 - y1));
        Canvas.SetLeft(CropSelectionBox, _cropRectDisplay.X);
        Canvas.SetTop(CropSelectionBox, _cropRectDisplay.Y);
        CropSelectionBox.Width = _cropRectDisplay.Width;
        CropSelectionBox.Height = _cropRectDisplay.Height;
    }

    private void BtnApplyCrop_Click(object sender, RoutedEventArgs e)
    {
        if (_originalBitmap == null || _cropRectDisplay.IsEmpty || _cropRectDisplay.Width < 10 || _cropRectDisplay.Height < 10)
        {
            ToggleCropMode(false);
            return;
        }

        try
        {
            var currentSrc = TargetImage.Source as BitmapSource ?? _originalBitmap;
            double dispW = TargetImage.ActualWidth;
            double dispH = TargetImage.ActualHeight;
            if (dispW <= 0 || dispH <= 0) return;

            double scaleX = currentSrc.PixelWidth / dispW;
            double scaleY = currentSrc.PixelHeight / dispH;

            int px = Math.Clamp((int)Math.Round(_cropRectDisplay.X * scaleX), 0, currentSrc.PixelWidth - 1);
            int py = Math.Clamp((int)Math.Round(_cropRectDisplay.Y * scaleY), 0, currentSrc.PixelHeight - 1);
            int pw = Math.Clamp((int)Math.Round(_cropRectDisplay.Width * scaleX), 1, currentSrc.PixelWidth - px);
            int ph = Math.Clamp((int)Math.Round(_cropRectDisplay.Height * scaleY), 1, currentSrc.PixelHeight - py);

            var cropped = new CroppedBitmap(currentSrc, new Int32Rect(px, py, pw, ph));
            cropped.Freeze();

            _originalBitmap = cropped;
            _rotationAngle = 0;
            _flipH = false;
            _flipV = false;
            DrawingCanvas.Strokes.Clear();
            _redoStrokes.Clear();
            ToggleCropMode(false);
            ApplyTransformsAndFilters();
        }
        catch (Exception ex)
        {
            PrimeDialogWindow.Alert("Ошибка обрезки", ex.Message, "ОК", owner: this);
        }
    }

    private void FilterSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtBrightness != null && SliderBrightness != null)
            TxtBrightness.Text = $"{(int)SliderBrightness.Value}";
        if (TxtContrast != null && SliderContrast != null)
            TxtContrast.Text = $"{(int)SliderContrast.Value}";
        if (TxtSaturation != null && SliderSaturation != null)
            TxtSaturation.Text = $"{(int)SliderSaturation.Value}";
        if (TxtTemperature != null && SliderTemperature != null)
            TxtTemperature.Text = $"{(int)SliderTemperature.Value}";
        if (TxtVignette != null && SliderVignette != null)
            TxtVignette.Text = $"{(int)SliderVignette.Value}%";

        ApplyTransformsAndFilters();
    }

    private void SliderBrushSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (DrawingCanvas == null) return;
        double sz = Math.Round(e.NewValue);
        if (TxtBrushSize != null) TxtBrushSize.Text = $"{sz} px";
        DrawingCanvas.DefaultDrawingAttributes.Width = sz;
        DrawingCanvas.DefaultDrawingAttributes.Height = sz;
    }

    private void ColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string hex)
        {
            _activeColor = (Color)ColorConverter.ConvertFromString(hex);
            DrawingCanvas.DefaultDrawingAttributes.Color = _activeColor;
            if (RadioEraser?.IsChecked == true)
            {
                RadioBrush.IsChecked = true;
            }
        }
    }

    private void DrawingMode_Checked(object sender, RoutedEventArgs e)
    {
        if (DrawingCanvas == null) return;
        if (RadioEraser?.IsChecked == true)
        {
            DrawingCanvas.EditingMode = InkCanvasEditingMode.EraseByStroke;
        }
        else if (RadioMarker?.IsChecked == true)
        {
            DrawingCanvas.DefaultDrawingAttributes.IsHighlighter = true;
            DrawingCanvas.EditingMode = InkCanvasEditingMode.Ink;
        }
        else
        {
            DrawingCanvas.DefaultDrawingAttributes.IsHighlighter = false;
            DrawingCanvas.EditingMode = InkCanvasEditingMode.Ink;
        }
    }

    private void BtnAddTextOverlay_Click(object sender, RoutedEventArgs e)
    {
        string text = TxtOverlayInput?.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(text)) return;

        var label = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(140, 15, 23, 42)),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 5, 10, 5),
            Cursor = Cursors.SizeAll,
            Child = new TextBlock
            {
                Text = text,
                Foreground = new SolidColorBrush(_activeColor),
                FontSize = 20,
                FontWeight = FontWeights.Bold
            }
        };

        double startX = Math.Max(16, (TargetImage.ActualWidth - 120) / 2);
        double startY = Math.Max(16, (TargetImage.ActualHeight - 40) / 2);
        Canvas.SetLeft(label, startX);
        Canvas.SetTop(label, startY);

        label.MouseLeftButtonDown += (s, args) =>
        {
            _draggedTextElement = label;
            _dragTextOffset = args.GetPosition(label);
            label.CaptureMouse();
            args.Handled = true;
        };
        label.MouseMove += (s, args) =>
        {
            if (_draggedTextElement != label) return;
            var pos = args.GetPosition(TextOverlayCanvas);
            Canvas.SetLeft(label, Math.Clamp(pos.X - _dragTextOffset.X, 0, Math.Max(0, TextOverlayCanvas.ActualWidth - label.ActualWidth)));
            Canvas.SetTop(label, Math.Clamp(pos.Y - _dragTextOffset.Y, 0, Math.Max(0, TextOverlayCanvas.ActualHeight - label.ActualHeight)));
        };
        label.MouseLeftButtonUp += (s, args) =>
        {
            if (_draggedTextElement == label)
            {
                _draggedTextElement = null;
                label.ReleaseMouseCapture();
            }
        };
        label.MouseRightButtonUp += (s, args) => TextOverlayCanvas.Children.Remove(label);

        TextOverlayCanvas.Children.Add(label);
        TxtOverlayInput!.Text = string.Empty;
    }

    private void BtnUndo_Click(object sender, RoutedEventArgs e)
    {
        if (DrawingCanvas.Strokes.Count > 0)
        {
            var last = DrawingCanvas.Strokes[DrawingCanvas.Strokes.Count - 1];
            DrawingCanvas.Strokes.RemoveAt(DrawingCanvas.Strokes.Count - 1);
            _redoStrokes.Push(last);
        }
    }

    private void BtnRedo_Click(object sender, RoutedEventArgs e)
    {
        if (_redoStrokes.Count > 0)
        {
            DrawingCanvas.Strokes.Add(_redoStrokes.Pop());
        }
    }

    private void BtnReset_Click(object sender, RoutedEventArgs e)
    {
        _originalBitmap = _baseBitmap;
        _rotationAngle = 0;
        _flipH = false;
        _flipV = false;
        _activeFilter = "none";
        if (SliderBrightness != null) SliderBrightness.Value = 0;
        if (SliderContrast != null) SliderContrast.Value = 0;
        if (SliderSaturation != null) SliderSaturation.Value = 0;
        if (SliderTemperature != null) SliderTemperature.Value = 0;
        if (SliderVignette != null) SliderVignette.Value = 0;
        DrawingCanvas.Strokes.Clear();
        _redoStrokes.Clear();
        TextOverlayCanvas.Children.Clear();
        ToggleCropMode(false);
        ApplyTransformsAndFilters();
    }

    private BitmapSource RenderFinalImage()
    {
        var bmpSource = TargetImage.Source as BitmapSource ?? _originalBitmap!;
        int outW = bmpSource.PixelWidth;
        int outH = bmpSource.PixelHeight;

        double scaleX = (double)outW / (TargetImage.ActualWidth > 0 ? TargetImage.ActualWidth : outW);
        double scaleY = (double)outH / (TargetImage.ActualHeight > 0 ? TargetImage.ActualHeight : outH);

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(bmpSource, new Rect(0, 0, outW, outH));

            if (DrawingCanvas.Strokes.Count > 0)
            {
                dc.PushTransform(new ScaleTransform(scaleX, scaleY));
                DrawingCanvas.Strokes.Draw(dc);
                dc.Pop();
            }

            if (TextOverlayCanvas.Children.Count > 0)
            {
                dc.PushTransform(new ScaleTransform(scaleX, scaleY));
                foreach (UIElement child in TextOverlayCanvas.Children)
                {
                    if (child is FrameworkElement fe)
                    {
                        var brush = new VisualBrush(fe);
                        double x = Canvas.GetLeft(fe);
                        double y = Canvas.GetTop(fe);
                        if (double.IsNaN(x)) x = 0;
                        if (double.IsNaN(y)) y = 0;
                        dc.DrawRectangle(brush, null, new Rect(x, y, fe.ActualWidth, fe.ActualHeight));
                    }
                }
                dc.Pop();
            }
        }

        var rtb = new RenderTargetBitmap(outW, outH, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    private void SaveBitmapToFile(BitmapSource source, string path)
    {
        BitmapEncoder encoder = path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
            ? new JpegBitmapEncoder { QualityLevel = 92 }
            : new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private void BtnSaveDisk_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Сохранить отредактированное фото",
            Filter = "Изображение PNG (*.png)|*.png|Изображение JPEG (*.jpg)|*.jpg",
            FileName = "prime_edited_photo.png"
        };
        if (dlg.ShowDialog() == true)
        {
            var final = RenderFinalImage();
            SaveBitmapToFile(final, dlg.FileName);
            PrimeDialogWindow.Alert("Прайм", "Изображение успешно сохранено!", "Отлично", owner: this);
        }
    }

    private void BtnApply_Click(object sender, RoutedEventArgs e)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "PrimeDesktop");
        Directory.CreateDirectory(tempDir);
        string outPath = Path.Combine(tempDir, $"edited_{Guid.NewGuid():N}.png");

        var final = RenderFinalImage();
        SaveBitmapToFile(final, outPath);

        ResultFilePath = outPath;
        DialogResult = true;
        Close();
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
