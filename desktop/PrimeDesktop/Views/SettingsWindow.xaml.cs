using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PrimeDesktop.Services;
using PrimeDesktop.ViewModels;

namespace PrimeDesktop.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();

        StateChanged += Window_StateChanged;
        Loaded += Window_Loaded;
        SizeChanged += Window_SizeChanged;
        Closing += Window_Closing;
        PreviewKeyDown += Window_PreviewKeyDown;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        ThemeManager.ApplyWindowDwm(this);
        WindowUtils.EnableNativeWindowAnimations(this);
        WindowUtils.EnableWindowMinMaxHook(this);
        UpdateAdaptiveSettingsLayout(ActualWidth);
        if (SettingsSidebarScroll != null)
        {
            SettingsSidebarScroll.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent,
                new RoutedEventHandler((_, _) =>
                {
                    if (ActualWidth < 720 && !_isCompactDetailOpen)
                    {
                        _isCompactDetailOpen = true;
                        UpdateAdaptiveSettingsLayout(ActualWidth);
                        PlaySettingsTabTransition();
                    }
                }));
        }
        if (DataContext is MainViewModel vm)
        {
            vm.CaptureSettingsSnapshot();
            vm.PropertyChanged += ViewModel_PropertyChanged;
        }
    }

    private void PlayWindowEntrance()
    {
        if (RootGrid == null) return;
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        var fade = new System.Windows.Media.Animation.DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease };
        RootGrid.BeginAnimation(UIElement.OpacityProperty, fade);
        if (RootGridTransform != null)
        {
            var slide = new System.Windows.Media.Animation.DoubleAnimation(14.0, 0.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease };
            RootGridTransform.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, slide);
        }
    }

    private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.SelectedSettingsTab))
        {
            Dispatcher.BeginInvoke(PlaySettingsTabTransition);
        }
    }

    private void PlaySettingsTabTransition()
    {
        if (SettingsContentHost == null || SettingsContentTranslate == null) return;
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        var fade = new System.Windows.Media.Animation.DoubleAnimation(0.35, 1.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease };
        var slide = new System.Windows.Media.Animation.DoubleAnimation(10.0, 0.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease };
        SettingsContentHost.BeginAnimation(UIElement.OpacityProperty, fade);
        SettingsContentTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, slide);
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateAdaptiveSettingsLayout(e.NewSize.Width);
    }

    private bool _isCompactDetailOpen = false;

    private void BtnSettingsCompactBack_Click(object sender, RoutedEventArgs e)
    {
        _isCompactDetailOpen = false;
        UpdateAdaptiveSettingsLayout(ActualWidth);
    }

    private void UpdateAdaptiveSettingsLayout(double width)
    {
        if (ColSettingsSidebar == null || ColSettingsContent == null || SettingsSidebarScroll == null || CompactSettingsTabsBar == null) return;
        bool isCompact = width < 720;
        CompactSettingsTabsBar.Visibility = Visibility.Collapsed;

        if (isCompact)
        {
            if (_isCompactDetailOpen)
            {
                ColSettingsSidebar.Width = new GridLength(0);
                ColSettingsContent.Width = new GridLength(1, GridUnitType.Star);
                SettingsSidebarScroll.Visibility = Visibility.Collapsed;
                if (SettingsContentBorder != null) SettingsContentBorder.Visibility = Visibility.Visible;
                if (BtnSettingsCompactBack != null) BtnSettingsCompactBack.Visibility = Visibility.Visible;
            }
            else
            {
                ColSettingsSidebar.Width = new GridLength(1, GridUnitType.Star);
                ColSettingsContent.Width = new GridLength(0);
                SettingsSidebarScroll.Visibility = Visibility.Visible;
                SettingsSidebarScroll.Margin = new Thickness(0);
                if (SettingsContentBorder != null) SettingsContentBorder.Visibility = Visibility.Collapsed;
                if (BtnSettingsCompactBack != null) BtnSettingsCompactBack.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            _isCompactDetailOpen = false;
            ColSettingsSidebar.Width = new GridLength(270);
            ColSettingsContent.Width = new GridLength(1, GridUnitType.Star);
            SettingsSidebarScroll.Visibility = Visibility.Visible;
            SettingsSidebarScroll.Margin = new Thickness(0, 0, 14, 0);
            if (SettingsContentBorder != null) SettingsContentBorder.Visibility = Visibility.Visible;
            if (BtnSettingsCompactBack != null) BtnSettingsCompactBack.Visibility = Visibility.Collapsed;
        }
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.PropertyChanged -= ViewModel_PropertyChanged;
            if (vm.HasPendingSettingsChanges)
            {
                vm.RevertSettingsToSnapshot();
            }
        }
    }

    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            if (e.ClickCount == 2)
            {
                BtnMaximize_Click(sender, e);
                return;
            }

            if (WindowState == WindowState.Maximized)
            {
                var mousePos = PointToScreen(e.GetPosition(this));
                var ratio = e.GetPosition(this).X / Math.Max(ActualWidth, 1);
                WindowState = WindowState.Normal;
                Left = mousePos.X - (ActualWidth * ratio);
                Top = mousePos.Y - 18;
            }

            DragMove();
        }
    }

    private void BtnMinimize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void BtnMaximize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = (WindowState == WindowState.Maximized) ? WindowState.Normal : WindowState.Maximized;
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        CancelAndClose();
    }

    public void CancelAndClose()
    {
        if (DataContext is MainViewModel vm && vm.HasPendingSettingsChanges)
        {
            vm.RevertSettingsToSnapshot();
        }
        Close();
    }

    private async void BtnApply_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            var btn = sender as Button;
            string originalText = btn?.Content?.ToString() ?? "Применить";
            if (btn != null)
            {
                btn.Content = "✓ Применено!";
                btn.IsEnabled = false;
            }

            await vm.ApplyAndSaveSettingsAsync(updateSnapshot: false);
            await Task.Delay(650);

            vm.CaptureSettingsSnapshot();

            if (btn != null)
            {
                btn.Content = originalText;
                btn.IsEnabled = true;
            }
        }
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

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (ActualWidth < 720 && _isCompactDetailOpen)
            {
                _isCompactDetailOpen = false;
                UpdateAdaptiveSettingsLayout(ActualWidth);
                e.Handled = true;
                return;
            }
            CancelAndClose();
            e.Handled = true;
        }
    }
}
