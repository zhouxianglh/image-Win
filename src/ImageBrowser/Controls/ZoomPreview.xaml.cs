using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ImageBrowser.Controls;

/// <summary>支持鼠标滚轮缩放与左键拖拽平移的图片预览控件。</summary>
public partial class ZoomPreview : UserControl
{
    private const double MinScale = 0.25;
    private const double MaxScale = 8.0;

    private double _scale = 1.0;
    private bool _dragging;
    private Point _last;

    public ZoomPreview()
    {
        InitializeComponent();
    }

    public void SetImage(ImageSource? source)
    {
        Img.Source = source;
        _scale = 1.0;
        Scale.ScaleX = Scale.ScaleY = 1.0;
        Pan.X = Pan.Y = 0;
    }

    /// <summary>预览背景是否为浅色（白色）。默认深色。</summary>
    public bool IsLightBackground { get; private set; }

    /// <summary>在深色 / 浅色背景之间切换，便于查看透明 PNG 上的深色内容。</summary>
    public void ToggleBackground()
    {
        IsLightBackground = !IsLightBackground;
        Root.Background = IsLightBackground
            ? new SolidColorBrush(Colors.White)
            : (Brush)FindResource("Bg");
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        var factor = e.Delta > 0 ? 1.1 : 1.0 / 1.1;
        _scale = Math.Clamp(_scale * factor, MinScale, MaxScale);
        Scale.ScaleX = Scale.ScaleY = _scale;
        e.Handled = true;
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        _dragging = true;
        _last = e.GetPosition(this);
        ((UIElement)sender).CaptureMouse();
        Cursor = Cursors.Hand;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        var p = e.GetPosition(this);
        Pan.X += p.X - _last.X;
        Pan.Y += p.Y - _last.Y;
        _last = p;
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || !_dragging) return;
        _dragging = false;
        ((UIElement)sender).ReleaseMouseCapture();
        Cursor = Cursors.Arrow;
    }
}
