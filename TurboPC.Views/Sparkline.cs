using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace TurboPC.Views;

/// <summary>
/// Piccolo grafico a linea degli ultimi valori (0–100), senza assi né etichette.
/// Usa il colore d'accento del tema attivo, riletto a ogni disegno.
/// </summary>
public class Sparkline : FrameworkElement
{
	private readonly List<double> _values = new List<double>();

	/// <summary>Quanti valori tenere (con un campione ogni 2 s, 40 = ultimo minuto e mezzo).</summary>
	public int Capacity { get; set; } = 40;

	public double Maximum { get; set; } = 100.0;

	public void Add(double value)
	{
		_values.Add(Math.Clamp(value, 0.0, Maximum));
		if (_values.Count > Capacity)
		{
			_values.RemoveAt(0);
		}
		InvalidateVisual();
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth;
		double h = ActualHeight;
		dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
		if (_values.Count < 2 || w <= 0 || h <= 2)
		{
			return;
		}
		Color color = (TryFindResource("AccentBrush") as SolidColorBrush)?.Color ?? Colors.DodgerBlue;
		double step = w / (Capacity - 1);
		double x0 = w - step * (_values.Count - 1);
		Point P(int i) => new Point(x0 + step * i, 1 + (h - 2) * (1.0 - _values[i] / Maximum));

		var line = new StreamGeometry();
		using (StreamGeometryContext c = line.Open())
		{
			c.BeginFigure(P(0), isFilled: false, isClosed: false);
			for (int i = 1; i < _values.Count; i++)
			{
				c.LineTo(P(i), isStroked: true, isSmoothJoin: true);
			}
		}
		line.Freeze();

		var area = new StreamGeometry();
		using (StreamGeometryContext c = area.Open())
		{
			c.BeginFigure(new Point(x0, h), isFilled: true, isClosed: true);
			for (int i = 0; i < _values.Count; i++)
			{
				c.LineTo(P(i), isStroked: false, isSmoothJoin: true);
			}
			c.LineTo(new Point(w, h), isStroked: false, isSmoothJoin: false);
		}
		area.Freeze();

		var fill = new LinearGradientBrush(Color.FromArgb(70, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B), 90.0);
		fill.Freeze();
		var pen = new Pen(new SolidColorBrush(color), 1.6) { LineJoin = PenLineJoin.Round };
		pen.Freeze();
		dc.DrawGeometry(fill, null, area);
		dc.DrawGeometry(null, pen, line);
	}
}
