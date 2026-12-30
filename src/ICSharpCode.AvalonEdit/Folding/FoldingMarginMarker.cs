// Copyright (c) 2014 AlphaSierraPapa for the SharpDevelop Team
// 
// Permission is hereby granted, free of charge, to any person obtaining a copy of this
// software and associated documentation files (the "Software"), to deal in the Software
// without restriction, including without limitation the rights to use, copy, modify, merge,
// publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons
// to whom the Software is furnished to do so, subject to the following conditions:
// 
// The above copyright notice and this permission notice shall be included in all copies or
// substantial portions of the Software.
// 
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
// INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR
// PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE
// FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
// OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER
// DEALINGS IN THE SOFTWARE.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using ICSharpCode.AvalonEdit.Rendering;
using ICSharpCode.AvalonEdit.Utils;

namespace ICSharpCode.AvalonEdit.Folding
{
	sealed class FoldingMarginMarker : UIElement
	{
		internal VisualLine VisualLine;
		internal FoldingSection FoldingSection;

		bool isExpanded;

		public bool IsExpanded {
			get { return isExpanded; }
			set {
				if (isExpanded != value) {
					isExpanded = value;
					InvalidateVisual();
				}
				if (FoldingSection != null)
					FoldingSection.IsFolded = !value;
			}
		}

		protected override void OnMouseDown(MouseButtonEventArgs e)
		{
			base.OnMouseDown(e);
			if (!e.Handled) {
				if (e.ChangedButton == MouseButton.Left) {
					IsExpanded = !IsExpanded;
					e.Handled = true;
				}
			}
		}

		const double MarginSizeFactor = 0.7;

		protected override Size MeasureCore(Size availableSize)
		{
			double size = MarginSizeFactor * FoldingMargin.SizeFactor * (double)GetValue(TextBlock.FontSizeProperty);
			size = PixelSnapHelpers.RoundToOdd(size, PixelSnapHelpers.GetPixelSize(this).Width);
			return new Size(size, size);
		}

        protected override void OnRender(DrawingContext drawingContext)
        {
            FoldingMargin margin = VisualParent as FoldingMargin;
            if (margin == null || TryDrawIcon(drawingContext, margin))
            {
                return;
            }

            Pen activePen = new Pen(margin.SelectedFoldingMarkerBrush, 1);
            Pen inactivePen = new Pen(margin.FoldingMarkerBrush, 1);
            activePen.StartLineCap = inactivePen.StartLineCap = PenLineCap.Square;
            activePen.EndLineCap = inactivePen.EndLineCap = PenLineCap.Square;
            Size pixelSize = PixelSnapHelpers.GetPixelSize(this);
            Rect rect = new Rect(pixelSize.Width / 2,
                                 pixelSize.Height / 2,
                                 this.RenderSize.Width - pixelSize.Width,
                                 this.RenderSize.Height - pixelSize.Height);
            drawingContext.DrawRectangle(
                IsMouseDirectlyOver ? margin.SelectedFoldingMarkerBackgroundBrush : margin.FoldingMarkerBackgroundBrush,
                IsMouseDirectlyOver ? activePen : inactivePen, rect);
            double middleX = rect.Left + rect.Width / 2;
            double middleY = rect.Top + rect.Height / 2;
            double space = PixelSnapHelpers.Round(rect.Width / 8, pixelSize.Width) + pixelSize.Width;
            drawingContext.DrawLine(activePen,
                                    new Point(rect.Left + space, middleY),
                                    new Point(rect.Right - space, middleY));
            if (!isExpanded)
            {
                drawingContext.DrawLine(activePen,
                                        new Point(middleX, rect.Top + space),
                                        new Point(middleX, rect.Bottom - space));
            }
        }

        /// <summary>宿主提供折叠图标时沿用边栏的主题色与点击区域，否则继续绘制原生加减号。</summary>
        private bool TryDrawIcon(DrawingContext context, FoldingMargin margin)
        {
            string key = isExpanded ? "FoldingMargin.ExpandedIcon" : "FoldingMargin.CollapsedIcon";
            if (!(margin.TryFindResource(key) is Geometry outline))
            {
                return false;
            }

            Rect bounds = outline.Bounds;
            if (bounds.IsEmpty || bounds.Width == 0 || bounds.Height == 0)
            {
                return false;
            }

            // 背景遮住折叠线，按轮廓的实际边界缩放，抵消字体留白。
            var foreground = IsMouseDirectlyOver ? margin.SelectedFoldingMarkerBrush : margin.FoldingMarkerBrush;
            var background = IsMouseDirectlyOver ? margin.SelectedFoldingMarkerBackgroundBrush : margin.FoldingMarkerBackgroundBrush;
            context.DrawRectangle(background, null, new Rect(RenderSize));
            double scaleX = RenderSize.Width / bounds.Width;
            double scaleY = RenderSize.Height / bounds.Height;
            var transform = new Matrix(scaleX, 0, 0, scaleY, -bounds.Left * scaleX, -bounds.Top * scaleY);
            context.PushTransform(new MatrixTransform(transform));
            context.DrawGeometry(foreground, null, outline);
            context.Pop();
            return true;
        }

		protected override void OnIsMouseDirectlyOverChanged(DependencyPropertyChangedEventArgs e)
		{
			base.OnIsMouseDirectlyOverChanged(e);
			InvalidateVisual();
		}
	}
}
