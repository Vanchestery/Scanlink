namespace Scanlink.Web;

/// <summary>
/// Файл с диска браузера. В памяти лежат заголовок и одно окно байт, не вся запись.
/// </summary>
sealed class LocalSlice : Stream
{
    private readonly long _length;
    private byte[] _prefix = [];
    private long _from;
    private byte[] _span = [];
    private long _position;

    public LocalSlice(long length)
    {
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));
        _length = length;
    }

    public void Prefix(byte[] bytes) => _prefix = bytes ?? [];

    public void Window(long from, byte[] bytes)
    {
        if (from < 0)
            throw new ArgumentOutOfRangeException(nameof(from));
        _from = from;
        _span = bytes ?? [];
    }

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Length => _length;

    public override long Position
    {
        get => _position;
        set
        {
            if (value < 0 || value > _length)
                throw new ArgumentOutOfRangeException(nameof(value));
            _position = value;
        }
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (count <= 0 || _position >= _length)
            return 0;

        var left = (int)Math.Min(count, _length - _position);
        var written = 0;
        while (written < left)
        {
            if (!TryTake(buffer, offset + written, left - written, out var step))
                throw new EndOfStreamException("Этого места в файле ещё нет в памяти.");
            written += step;
        }

        return written;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        var next = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => _length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin)),
        };
        Position = next;
        return _position;
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private bool TryTake(byte[] buffer, int offset, int count, out int step)
    {
        step = 0;
        if (_position < _prefix.Length)
        {
            step = (int)Math.Min(count, _prefix.Length - _position);
            _prefix.AsSpan((int)_position, step).CopyTo(buffer.AsSpan(offset, step));
            _position += step;
            return true;
        }

        if (_span.Length > 0 && _position >= _from && _position < _from + _span.Length)
        {
            var at = (int)(_position - _from);
            step = Math.Min(count, _span.Length - at);
            _span.AsSpan(at, step).CopyTo(buffer.AsSpan(offset, step));
            _position += step;
            return true;
        }

        return false;
    }
}
