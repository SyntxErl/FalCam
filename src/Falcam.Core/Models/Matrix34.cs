namespace Falcam.Core.Models;

/// <summary>A place and a direction as 3 rows of 4: a turn, and in the last column a shift.</summary>
public static class Matrix34
{
    /// <summary>Nowhere else, and not turned.</summary>
    public static double[] None => [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0];

    /// <summary>What lies at <paramref name="inner"/> in something that lies at <paramref name="outer"/>.</summary>
    public static double[] Multiply(double[] outer, double[] inner)
    {
        ArgumentNullException.ThrowIfNull(outer);
        ArgumentNullException.ThrowIfNull(inner);
        var m = new double[12];
        for (int row = 0; row < 12; row += 4)
        {
            for (int column = 0; column < 4; column++)
                m[row + column] = outer[row] * inner[column] + outer[row + 1] * inner[column + 4] + outer[row + 2] * inner[column + 8];
            m[row + 3] += outer[row + 3];
        }
        return m;
    }
}
