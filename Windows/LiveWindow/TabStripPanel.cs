using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Spark
{
	/// <summary>
	/// Horizontal tab strip that keeps every tab at its normal size and, when they don't all fit,
	/// narrows the widest tabs first (all tabs wider than a shared cap are cut to that cap) so
	/// their labels get trimmed instead of the whole strip being scaled down.
	/// </summary>
	public class TabStripPanel : Panel
	{
		/// <summary>No tab is narrowed below this (roughly icon plus a couple of letters).</summary>
		public double MinItemWidth { get; set; } = 44;

		private double cap = double.PositiveInfinity;

		protected override Size MeasureOverride(Size available)
		{
			UIElement[] items = InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToArray();
			double height = 0;
			foreach (UIElement c in items)
			{
				c.Measure(new Size(double.PositiveInfinity, available.Height));
			}

			double[] widths = items.Select(c => c.DesiredSize.Width).ToArray();
			cap = FindCap(widths, available.Width);

			double total = 0;
			foreach (UIElement c in items)
			{
				if (c.DesiredSize.Width > cap) c.Measure(new Size(cap, available.Height));
				total += Math.Min(c.DesiredSize.Width, cap);
				height = Math.Max(height, c.DesiredSize.Height);
			}

			return new Size(double.IsInfinity(available.Width) ? total : Math.Min(total, available.Width), height);
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			double x = 0;
			foreach (UIElement c in InternalChildren)
			{
				if (c.Visibility == Visibility.Collapsed) continue;
				double w = Math.Min(c.DesiredSize.Width, cap);
				c.Arrange(new Rect(x, 0, w, finalSize.Height));
				x += w;
			}

			return finalSize;
		}

		/// <summary>Largest cap such that sum(min(width, cap)) fits; infinity when everything fits.</summary>
		private double FindCap(double[] widths, double available)
		{
			if (double.IsInfinity(available) || widths.Sum() <= available) return double.PositiveInfinity;

			double[] sorted = widths.OrderBy(w => w).ToArray();
			double used = 0;
			for (int i = 0; i < sorted.Length; i++)
			{
				int remaining = sorted.Length - i;
				double c = (available - used) / remaining;
				if (c <= sorted[i]) return Math.Max(MinItemWidth, Math.Floor(c));
				used += sorted[i];
			}

			return double.PositiveInfinity;
		}
	}
}
