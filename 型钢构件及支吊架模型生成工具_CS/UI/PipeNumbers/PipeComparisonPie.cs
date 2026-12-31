using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace SteelSectionProbe.PipeNumbers
{
    /// <summary>
    /// 管线对照总览圆饼：已匹配、模型待补、模型多出共用并集分母。
    /// 三类自 12 点方向顺时针绘制；零值类别不占角度，无数据时显示底轨。
    /// </summary>
    internal sealed class PipeComparisonPie : FrameworkElement
    {
        private const double StartAngleDegrees = -90.0;
        private const double SeparatorThickness = 1.5;
        private PipeComparisonStatistics stats;
        private Brush bothBrush;
        private Brush tableOnlyBrush;
        private Brush modelOnlyBrush;
        private Brush emptyBrush;
        private Brush separatorBrush = Brushes.White;

        internal void Update(PipeComparisonStatistics value, Brush both, Brush tableOnly,
            Brush modelOnly, Brush empty, Brush separator)
        {
            stats = value;
            bothBrush = both;
            tableOnlyBrush = tableOnly;
            modelOnlyBrush = modelOnly;
            emptyBrush = empty;
            separatorBrush = separator ?? Brushes.White;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            base.OnRender(drawingContext);
            double diameter = Math.Min(ActualWidth, ActualHeight);
            if (diameter <= 0 || double.IsNaN(diameter) || double.IsInfinity(diameter)) return;
            var center = new Point(ActualWidth / 2.0, ActualHeight / 2.0);
            double radius = Math.Max(0, diameter / 2.0 - SeparatorThickness);
            if (radius <= 0) return;

            var separatorPen = new Pen(separatorBrush, SeparatorThickness);
            separatorPen.Freeze();
            if (stats == null || stats.UnionCount <= 0)
            {
                if (emptyBrush != null)
                    drawingContext.DrawEllipse(emptyBrush, separatorPen, center, radius, radius);
                return;
            }

            var slices = new List<PieSlice>
            {
                new PieSlice(stats.BothCount, stats.BothShare, bothBrush),
                new PieSlice(stats.TableOnlyCount, stats.TableOnlyShare, tableOnlyBrush),
                new PieSlice(stats.ModelOnlyCount, stats.ModelOnlyShare, modelOnlyBrush)
            };
            int visible = 0;
            foreach (PieSlice slice in slices)
                if (slice.Count > 0 && slice.Brush != null) visible++;
            if (visible == 0) return;
            if (visible == 1)
            {
                foreach (PieSlice slice in slices)
                    if (slice.Count > 0 && slice.Brush != null)
                        drawingContext.DrawEllipse(slice.Brush, separatorPen, center, radius, radius);
                return;
            }

            double startAngle = StartAngleDegrees;
            foreach (PieSlice slice in slices)
            {
                double sweep = slice.Share * 360.0;
                if (slice.Count <= 0 || slice.Brush == null || sweep <= 0.0) continue;
                drawingContext.DrawGeometry(slice.Brush, separatorPen,
                    CreateSector(center, radius, startAngle, sweep));
                startAngle += sweep;
            }
        }

        private static Geometry CreateSector(Point center, double radius,
            double startAngle, double sweepAngle)
        {
            // 多色时每个扇区必小于 360°；这里只生成扇形，完整单色圆由 DrawEllipse 绘制。
            double sweep = Math.Min(359.999999, Math.Max(0.000001, sweepAngle));
            Point startPoint = PointOnCircle(center, radius, startAngle);
            Point endPoint = PointOnCircle(center, radius, startAngle + sweep);
            var geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                context.BeginFigure(center, true, true);
                context.LineTo(startPoint, true, false);
                context.ArcTo(endPoint, new Size(radius, radius), 0,
                    sweep > 180.0, SweepDirection.Clockwise, true, false);
                context.LineTo(center, true, false);
            }
            geometry.Freeze();
            return geometry;
        }

        private static Point PointOnCircle(Point center, double radius, double angleDegrees)
        {
            double radians = angleDegrees * Math.PI / 180.0;
            return new Point(center.X + radius * Math.Cos(radians),
                center.Y + radius * Math.Sin(radians));
        }

        private sealed class PieSlice
        {
            internal PieSlice(int count, double share, Brush brush)
            {
                Count = count;
                Share = share;
                Brush = brush;
            }

            internal int Count { get; private set; }
            internal double Share { get; private set; }
            internal Brush Brush { get; private set; }
        }
    }
}
