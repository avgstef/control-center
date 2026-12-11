namespace avgstef.Core.Collections;

public static class SeriesMath
{
    /// <summary>The most recent <paramref name="count"/> values (all of them when there are fewer).</summary>
    public static double[] TakeLast(double[] values, int count)
    {
        ArgumentNullException.ThrowIfNull(values);
        return count >= values.Length ? values : values[^Math.Max(0, count)..];
    }

    /// <summary>Averages neighbouring values so a graph never draws more than <paramref name="maxPoints"/> points.</summary>
    public static double[] Downsample(double[] values, int maxPoints)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPoints, 2);
        if (values.Length <= maxPoints)
        {
            return values;
        }

        var result = new double[maxPoints];
        var bucket = (double)values.Length / maxPoints;
        for (var i = 0; i < maxPoints; i++)
        {
            var start = (int)Math.Floor(i * bucket);
            var end = Math.Min(values.Length, (int)Math.Floor((i + 1) * bucket));
            if (end <= start)
            {
                end = start + 1;
            }

            double sum = 0;
            for (var j = start; j < end; j++)
            {
                sum += values[j];
            }

            result[i] = sum / (end - start);
        }

        return result;
    }
}
