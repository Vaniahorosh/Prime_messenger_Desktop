using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PrimeDesktop.Models;

namespace PrimeDesktop.Converters;

public class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool b = value is bool flag && flag;
        if (Invert) b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is Visibility vis && vis == Visibility.Visible;
    }
}

public class HexToBrushConverter : IValueConverter
{
    private static readonly System.Windows.Media.BrushConverter _converter = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is string hex && !string.IsNullOrWhiteSpace(hex))
        {
            try
            {
                return (System.Windows.Media.Brush)_converter.ConvertFromString(hex)!;
            }
            catch { }
        }
        return System.Windows.Media.Brushes.Gray;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class ConnectionStateColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is DeviceConnectionState state)
        {
            return state switch
            {
                DeviceConnectionState.Connected => "#2EA043", // Green
                DeviceConnectionState.Connecting => "#D29922", // Yellow/Amber
                _ => "#6E7681" // Gray
            };
        }
        return "#6E7681";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class MessageAlignmentConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool isFromMe = value is bool b && b;
        return isFromMe ? HorizontalAlignment.Right : HorizontalAlignment.Left;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class MessageBubbleBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool isFromMe = value is bool b && b;
        return Application.Current.Resources[isFromMe ? "SentBubbleBrush" : "ReceivedBubbleBrush"];
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class NullToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool isNull = value == null;
        if (Invert) isNull = !isNull;
        return isNull ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class NotNullToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value != null ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class EqualityToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool matches = false;
        if (value != null && parameter != null)
        {
            matches = string.Equals(value.ToString()?.Trim(), parameter.ToString()?.Trim(), StringComparison.OrdinalIgnoreCase);
        }
        if (Invert) matches = !matches;
        return matches ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class NonLockingImageConverter : IValueConverter
{
    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".mkv", ".webm", ".avi", ".3gp", ".wmv", ".flv"
    };

    private const int MaxCacheEntries = 300;
    private static readonly ConcurrentDictionary<string, (long LastWriteTicks, BitmapImage Image)> Cache = new();
    private static readonly ConcurrentQueue<string> CacheOrder = new();

    public static bool IsVideoPath(string path) => VideoExtensions.Contains(Path.GetExtension(path));

    public static bool TryGetCached(string path, int decodeWidth, out BitmapImage? bitmap)
    {
        bitmap = null;
        if (string.IsNullOrWhiteSpace(path) || IsVideoPath(path) || !File.Exists(path)) return false;

        try
        {
            long ticks = File.GetLastWriteTimeUtc(path).Ticks;
            string key = $"{path}|{decodeWidth}";
            if (Cache.TryGetValue(key, out var entry) && entry.LastWriteTicks == ticks)
            {
                bitmap = entry.Image;
                return true;
            }
        }
        catch { }
        return false;
    }

    public static BitmapImage? LoadBitmap(string path, int decodeWidth)
    {
        if (string.IsNullOrWhiteSpace(path) || IsVideoPath(path)) return null;

        try
        {
            if (!File.Exists(path)) return null;

            long ticks = File.GetLastWriteTimeUtc(path).Ticks;
            string key = $"{path}|{decodeWidth}";
            if (Cache.TryGetValue(key, out var cached) && cached.LastWriteTicks == ticks)
            {
                return cached.Image;
            }

            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0) return null;

            using var ms = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            if (decodeWidth > 0)
            {
                image.DecodePixelWidth = decodeWidth;
            }
            image.StreamSource = ms;
            image.EndInit();
            image.Freeze();

            Cache[key] = (ticks, image);
            CacheOrder.Enqueue(key);
            while (Cache.Count > MaxCacheEntries && CacheOrder.TryDequeue(out string? oldestKey))
            {
                Cache.TryRemove(oldestKey, out _);
            }

            return image;
        }
        catch
        {
            return null;
        }
    }

    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is string path && !string.IsNullOrWhiteSpace(path))
        {
            int decodeWidth = 500;
            if (parameter is string paramStr)
            {
                if (int.TryParse(paramStr, out int customWidth) && customWidth > 0)
                {
                    decodeWidth = customWidth;
                }
                else if ("full".Equals(paramStr, StringComparison.OrdinalIgnoreCase))
                {
                    decodeWidth = 0;
                }
            }
            return LoadBitmap(path, decodeWidth);
        }
        return null;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

/// <summary>
/// Attached helper that loads and decodes images off the UI thread with in-memory caching,
/// safely guarding against container recycling in virtualized lists.
/// </summary>
public static class AsyncImage
{
    public static readonly DependencyProperty SourcePathProperty = DependencyProperty.RegisterAttached(
        "SourcePath", typeof(string), typeof(AsyncImage), new PropertyMetadata(null, OnSourcePathChanged));

    public static readonly DependencyProperty DecodeWidthProperty = DependencyProperty.RegisterAttached(
        "DecodeWidth", typeof(int), typeof(AsyncImage), new PropertyMetadata(500));

    public static string? GetSourcePath(DependencyObject obj) => (string?)obj.GetValue(SourcePathProperty);
    public static void SetSourcePath(DependencyObject obj, string? value) => obj.SetValue(SourcePathProperty, value);

    public static int GetDecodeWidth(DependencyObject obj) => (int)obj.GetValue(DecodeWidthProperty);
    public static void SetDecodeWidth(DependencyObject obj, int value) => obj.SetValue(DecodeWidthProperty, value);

    private static void OnSourcePathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image img) return;

        string? path = e.NewValue as string;
        if (string.IsNullOrWhiteSpace(path) || NonLockingImageConverter.IsVideoPath(path))
        {
            img.Source = null;
            return;
        }

        int decodeWidth = GetDecodeWidth(img);
        if (NonLockingImageConverter.TryGetCached(path, decodeWidth, out var cached))
        {
            img.Source = cached;
            return;
        }

        img.Source = null;
        string expectedPath = path;
        _ = Task.Run(() =>
        {
            var bmp = NonLockingImageConverter.LoadBitmap(expectedPath, decodeWidth);
            if (bmp == null) return;

            img.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (string.Equals(GetSourcePath(img), expectedPath, StringComparison.Ordinal))
                {
                    img.Source = bmp;
                }
            });
        });
    }
}

public class InitialsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is string name && !string.IsNullOrWhiteSpace(name))
        {
            var parts = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[0].Length > 0 && parts[1].Length > 0)
            {
                return (char.ToUpper(parts[0][0]).ToString() + char.ToUpper(parts[1][0]).ToString());
            }
            if (parts.Length > 0 && parts[0].Length > 0)
            {
                return char.ToUpper(parts[0][0]).ToString();
            }
        }
        return "П";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}


public class ReactionSelectedBackgroundConverter : IValueConverter
{
    private static readonly System.Windows.Media.SolidColorBrush DefaultSelectedBrush = new(System.Windows.Media.Color.FromArgb(255, 29, 61, 106));
    private static readonly System.Windows.Media.SolidColorBrush FallbackNormalBrush = new(System.Windows.Media.Color.FromArgb(255, 20, 28, 40));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool isSel = value is bool b && b;
        if (!isSel)
        {
            return System.Windows.Application.Current?.TryFindResource("SurfaceBrush") as System.Windows.Media.Brush ?? FallbackNormalBrush;
        }
        return System.Windows.Application.Current?.TryFindResource("AccentSoftBrush") as System.Windows.Media.Brush ?? DefaultSelectedBrush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class ReactionSelectedBorderConverter : IValueConverter
{
    private static readonly System.Windows.Media.SolidColorBrush DefaultSelectedBrush = new(System.Windows.Media.Color.FromArgb(255, 59, 130, 246));
    private static readonly System.Windows.Media.SolidColorBrush FallbackNormalBrush = new(System.Windows.Media.Color.FromArgb(255, 36, 50, 70));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool isSel = value is bool b && b;
        if (!isSel)
        {
            return System.Windows.Application.Current?.TryFindResource("BorderBrush") as System.Windows.Media.Brush ?? FallbackNormalBrush;
        }
        return System.Windows.Application.Current?.TryFindResource("AccentBorderBrush") as System.Windows.Media.Brush ?? DefaultSelectedBrush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class ReactionCountBrushConverter : IValueConverter
{
    private static readonly System.Windows.Media.SolidColorBrush DefaultSelectedBrush = new(System.Windows.Media.Color.FromArgb(255, 96, 165, 250));
    private static readonly System.Windows.Media.SolidColorBrush NormalBrush = new(System.Windows.Media.Color.FromArgb(255, 148, 163, 184));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool isSel = value is bool b && b;
        if (!isSel) return NormalBrush;
        return System.Windows.Application.Current?.Resources["AccentBrush"] as System.Windows.Media.Brush ?? DefaultSelectedBrush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}
