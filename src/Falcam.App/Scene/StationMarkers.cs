using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Falcam.Core.Setup;
using Vector = System.Windows.Vector;

namespace Falcam.App.Scene;

/// <summary>The numbers of the stations, standing where they are on the aircraft and as large from anywhere.</summary>
internal sealed class StationMarkers(Canvas canvas)
{
    private const double Width = 24, Height = 18, Gap = 2;

    private sealed record Marker(int Number, Vector3 At, Border Label, Line Lead)
    {
        internal Point? Place { get; set; }
    }

    private static readonly Brush Back = new SolidColorBrush(Color.FromArgb(210, 20, 20, 20));
    private readonly List<Marker> _markers = [];
    private IReadOnlyList<PlacedStation> _stations = [];

    internal void Set(IReadOnlyList<PlacedStation> stations, int? selected)
    {
        if (!ReferenceEquals(stations, _stations))
        {
            _stations = stations;
            foreach (Marker m in _markers) { canvas.Children.Remove(m.Label); canvas.Children.Remove(m.Lead); }
            _markers.Clear();
            foreach (PlacedStation s in stations)
            {
                if (s.At is not double[] at) continue;
                var label = new Border
                {
                    Width = Width, Height = Height, Background = Back, BorderThickness = new Thickness(1),
                    Child = new TextBlock { Text = $"{s.Station.Number}", FontSize = 12, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                };
                var lead = new Line { Stroke = Ui.Brush("Dim"), StrokeThickness = 1 };
                canvas.Children.Insert(0, lead);
                canvas.Children.Add(label);
                _markers.Add(new Marker(s.Station.Number, new Vector3((float)at[3], (float)at[7], (float)at[11]), label, lead));
            }
        }
        foreach (Marker m in _markers) m.Label.BorderBrush = m.Number == selected ? Brushes.White : Brushes.Transparent;
    }

    /// <summary>Puts every number at its place on the picture, or hides them.</summary>
    /// <param name="place">Where a point of the model is on the picture; null hides all.</param>
    internal void Arrange(Func<Vector3, Point?>? place)
    {
        List<(Marker Marker, Point From)> seen = _markers.Select(m => (m, place?.Invoke(m.At))).Where(m => m.Item2 is not null).Select(m => (m.m, m.Item2!.Value)).ToList();
        Point[] at = seen.Select(s => s.From).ToArray();
        // Numbers that would cover each other move apart along the line between them.
        for (int round = 0; round < 40; round++)
        {
            bool moved = false;
            for (int i = 0; i < at.Length; i++)
            {
                for (int j = i + 1; j < at.Length; j++)
                {
                    Vector d = at[j] - at[i];
                    if (Math.Abs(d.X) >= Width + Gap || Math.Abs(d.Y) >= Height + Gap) continue;
                    if (d.Length < 0.5) d = new Vector(1, 0);
                    d.Normalize();
                    double push = Math.Min((Width + Gap) / Math.Max(Math.Abs(d.X), 1e-6), (Height + Gap) / Math.Max(Math.Abs(d.Y), 1e-6)) - (at[j] - at[i]).Length;
                    at[i] -= d * (push / 2 + 0.05);
                    at[j] += d * (push / 2 + 0.05);
                    moved = true;
                }
            }
            if (!moved) break;
        }

        foreach (Marker m in _markers) { m.Place = null; m.Label.Show(false); m.Lead.Show(false); }
        for (int i = 0; i < seen.Count; i++)
        {
            (Marker m, Point from) = seen[i];
            m.Place = at[i];
            m.Label.Show(true);
            Canvas.SetLeft(m.Label, Math.Round(at[i].X - Width / 2));
            Canvas.SetTop(m.Label, Math.Round(at[i].Y - Height / 2));
            if ((at[i] - from).Length < 8) continue;
            m.Lead.Show(true);
            (m.Lead.X1, m.Lead.Y1, m.Lead.X2, m.Lead.Y2) = (from.X, from.Y, at[i].X, at[i].Y);
        }
    }

    internal Point? PlaceOf(int number) => _markers.Find(m => m.Number == number)?.Place;

    /// <summary>The station whose number is under a point, or null.</summary>
    internal int? At(Point p) => _markers.FindLast(m => m.Place is Point c && Math.Abs(p.X - c.X) <= Width / 2 && Math.Abs(p.Y - c.Y) <= Height / 2)?.Number;
}
