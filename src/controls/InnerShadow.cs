// (not in pbrt-v4) InnerShadow.cs
//
// The inner shadow of a box (a text box, a drop box, the bar of a slider): the shape of the box with the same shape, moved down a pixel,
// taken from it, which leaves a thin dark edge at the top, blurred a little (a quarter of a pixel) to be smooth and cut to the box so that
// none of it is seen outside. It is put over the box and does not take the mouse.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace controls
{
    // InnerShadow Definition
    public sealed class InnerShadow : Border
    {
        // InnerShadow Public Methods
        public InnerShadow()
        {
            IsHitTestVisible = false;
            edge = new Path();
            edge.Fill = new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0));
            edge.Effect = new BlurEffect { Radius = 0.25, KernelType = KernelType.Gaussian };
            Child = edge;
        }

        // How far the shape is moved down, in pixels
        public double Offset
        {
            get { return offset; }
            set { offset = value; }
        }

        // InnerShadow Protected Methods
        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            double radius = CornerRadius.TopLeft;
            RectangleGeometry box = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), radius, radius);
            RectangleGeometry moved = new RectangleGeometry(new Rect(0, offset, ActualWidth, ActualHeight), radius, radius);
            // (the box less the box moved down: the shadow is what is left at the top)
            CombinedGeometry shadow = new CombinedGeometry(GeometryCombineMode.Exclude, box, moved);
            shadow.Freeze();
            edge.Data = shadow;
            box.Freeze();
            Clip = box;
        }

        // InnerShadow Private Members
        private readonly Path edge;
        private double offset = 1;
    }
}
