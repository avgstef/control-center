namespace avgstef.Core.Collections;

/// <summary>A fixed-capacity series that keeps the most recent values, used for live history graphs.</summary>
public sealed class RollingSeries
{
    private readonly double[] _buffer;
    private int _start;
    private int _count;

    public RollingSeries(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _buffer = new double[capacity];
    }

    public int Capacity => _buffer.Length;

    public int Count => _count;

    public void Add(double value)
    {
        if (_count < _buffer.Length)
        {
            _buffer[(_start + _count) % _buffer.Length] = value;
            _count++;
        }
        else
        {
            _buffer[_start] = value;
            _start = (_start + 1) % _buffer.Length;
        }
    }

    /// <summary>Oldest value first.</summary>
    public double[] ToArray()
    {
        var result = new double[_count];
        for (var i = 0; i < _count; i++)
        {
            result[i] = _buffer[(_start + i) % _buffer.Length];
        }

        return result;
    }

    public void Clear()
    {
        _start = 0;
        _count = 0;
    }
}
