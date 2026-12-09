using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace TurboPC.Views;

public class ChartSeries
{
	public string Name { get; init; } = "";

	public Brush Brush { get; init; } = Brushes.DodgerBlue;

	public string Unit { get; init; } = "";

	public string Format { get; init; } = "0";

	public List<Point> Points { get; } = new List<Point>();
}

// Grafico a linee semplice, disegnato a mano (niente librerie esterne).
public class LineChart : FrameworkElement
{
	public List<ChartSeries> Series { get; } = new List<ChartSeries>();

	public double? YMin { get; set; }

	public double? YMax { get; set; }

	public double? XMin { get; set; }

	public double? XMax { get; set; }

	public Func<double, string> XFormat { get; set; } = (double x) => x.ToString("0", CultureInfo.CurrentCulture);

	public string YFormat { get; set; } = "0";

	public string EmptyText { get; set; } = "Nessun dato";

	public void Refresh()
	{
		InvalidateVisual();
	}

	private Brush Res(string key, Brush fallback)
	{
		return (TryFindResource(key) as Brush) ?? fallback;
	}

	private FormattedText Text(string s, Brush brush, double size = 11)
	{
		return new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
	}

	protected override void OnRender(DrawingContext dc)
	{
		Brush sub = Res("SubBrush", Brushes.Gray);
		Brush text = Res("TextBrush", Brushes.White);
		Pen grid = new Pen(sub, 0.6) { DashStyle = DashStyles.Dot };
		grid.Freeze();
		double w = ActualWidth;
		double h = ActualHeight;
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
		const double left = 46, right = 12, top = 28, bottom = 22;
		Rect plot = new Rect(left, top, Math.Max(10, w - left - right), Math.Max(10, h - top - bottom));

		// Legenda con l'ultimo valore di ogni serie.
		double lx = left;
		foreach (ChartSeries s in Series)
		{
			string label = s.Name + ((s.Points.Count > 0) ? (": " + s.Points[^1].Y.ToString(s.Format, CultureInfo.CurrentCulture) + " " + s.Unit) : "");
			FormattedText ft = Text(label, text, 12);
			dc.DrawRoundedRectangle(s.Brush, null, new Rect(lx, 7, 10, 10), 2, 2);
			dc.DrawText(ft, new Point(lx + 15, 4));
			lx += ft.Width + 34;
		}

		List<Point> all = Series.SelectMany((ChartSeries s) => s.Points).ToList();
		if (all.Count == 0)
		{
			FormattedText ft = Text(EmptyText, sub, 12);
			dc.DrawText(ft, new Point(plot.Left + (plot.Width - ft.Width) / 2, plot.Top + (plot.Height - ft.Height) / 2));
			return;
		}
		double x0 = XMin ?? all.Min((Point p) => p.X);
		double x1 = Math.Max(XMax ?? double.MinValue, all.Max((Point p) => p.X));
		if (x1 - x0 < 1e-9)
		{
			x0 -= 1;
			x1 += 1;
		}
		double dataMin = all.Min((Point p) => p.Y);
		double dataMax = all.Max((Point p) => p.Y);
		double y0 = Math.Min(YMin ?? dataMin, dataMin);
		double y1 = Math.Max(YMax ?? dataMax, dataMax);
		double pad = Math.Max((y1 - y0) * 0.1, Math.Abs(y1) * 0.02 + 1e-9);
		if (!YMin.HasValue || dataMin < YMin)
		{
			y0 -= pad;
		}
		if (!YMax.HasValue || dataMax > YMax)
		{
			y1 += pad;
		}
		if (y1 - y0 < 1e-9)
		{
			y1 = y0 + 1;
		}

		Point Map(Point p)
		{
			return new Point(plot.Left + (p.X - x0) / (x1 - x0) * plot.Width, plot.Bottom - (p.Y - y0) / (y1 - y0) * plot.Height);
		}

		for (int i = 0; i <= 4; i++)
		{
			double v = y0 + (y1 - y0) * i / 4;
			double y = plot.Bottom - plot.Height * i / 4;
			dc.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
			FormattedText ft = Text(v.ToString(YFormat, CultureInfo.CurrentCulture), sub);
			dc.DrawText(ft, new Point(plot.Left - ft.Width - 6, y - ft.Height / 2));
		}
		int ticks = Math.Max(2, Math.Min(6, (int)(plot.Width / 110)));
		for (int i = 0; i <= ticks; i++)
		{
			double v = x0 + (x1 - x0) * i / ticks;
			FormattedText ft = Text(XFormat(v), sub);
			double x = plot.Left + plot.Width * i / ticks - ft.Width / 2;
			dc.DrawText(ft, new Point(Math.Clamp(x, 0, Math.Max(0, w - ft.Width)), plot.Bottom + 4));
		}

		dc.PushClip(new RectangleGeometry(new Rect(plot.Left - 4, plot.Top - 4, plot.Width + 8, plot.Height + 8)));
		foreach (ChartSeries s in Series)
		{
			if (s.Points.Count == 0)
			{
				continue;
			}
			// Copia del colore: congelare la penna congelerebbe anche il pennello condiviso del tema.
			Pen pen = new Pen(s.Brush.IsFrozen ? s.Brush : s.Brush.CloneCurrentValue(), 2) { LineJoin = PenLineJoin.Round };
			pen.Freeze();
			StreamGeometry g = new StreamGeometry();
			using (StreamGeometryContext c = g.Open())
			{
				c.BeginFigure(Map(s.Points[0]), isFilled: false, isClosed: false);
				c.PolyLineTo(s.Points.Skip(1).Select(Map).ToList(), isStroked: true, isSmoothJoin: true);
			}
			g.Freeze();
			dc.DrawGeometry(null, pen, g);
			if (s.Points.Count <= 40)
			{
				foreach (Point p in s.Points)
				{
					dc.DrawEllipse(s.Brush, null, Map(p), 3.2, 3.2);
				}
			}
		}
		dc.Pop();
	}
}
