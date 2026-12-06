using System.Text;

namespace Zhiwei.Core.Zhihu;

/// <summary>
/// 纯增量 SSE（Server-Sent Events）解析器：只做「字节 chunk → data 载荷」的解析，不做任何 IO，
/// 因此可以在单元测试中任意切片喂入。生命周期内内存占用为 O(当前事件)，适合直答流式读取。
/// </summary>
/// <remarks>
/// <para>支持的协议细节：</para>
/// <list type="bullet">
/// <item>行结束符支持 LF、CRLF、裸 CR（含 CRLF 被 chunk 从中间切开的情况）；</item>
/// <item><c>: keep-alive</c> 等注释行与未知字段忽略；空行派发事件；</item>
/// <item>同一事件的多行 <c>data:</c> 以 <c>\n</c> 拼接；<c>data:</c> 后仅去除一个前导空格（符合 SSE 规范）；</item>
/// <item>可选 UTF-8 BOM（允许被 chunk 切开）；UTF-8 多字节字符允许被 chunk 从中间切开，事件派发时统一解码；</item>
/// <item>单事件超过 <see cref="MaxEventBytes"/> 时抛 <see cref="ZhihuApiException.StreamInterrupted"/>，避免恶意流撑爆内存；</item>
/// <item><c>[DONE]</c> 会作为普通载荷返回，同时 <see cref="IsDone"/> 置为 <see langword="true"/>，调用方可据此停止读取。</item>
/// </list>
/// <para>本类型非线程安全：同一实例只允许单线程顺序调用 <see cref="Append"/> / <see cref="Complete"/>。</para>
/// </remarks>
public sealed class SseReader
{
    /// <summary>默认单事件字节上限（1 MiB）。</summary>
    public const int DefaultMaxEventBytes = 1024 * 1024;

    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];
    private static readonly byte[] DataField = "data"u8.ToArray();
    private const byte Lf = (byte)'\n';
    private const byte Cr = (byte)'\r';
    private const byte Colon = (byte)':';
    private const byte Space = (byte)' ';

    private readonly int _maxEventBytes;
    private readonly List<string> _completed = [];
    private readonly byte[] _bomPending = new byte[3];

    private byte[] _lineBuffer = new byte[512];
    private int _lineLength;
    private byte[] _dataBuffer = new byte[512];
    private int _dataLength;
    private bool _hasDataField;
    private bool _isDone;
    private bool _pendingLineFeed;
    private bool _bomChecked;
    private int _bomPendingLength;

    /// <summary>创建解析器。</summary>
    /// <param name="maxEventBytes">单事件字节上限，默认 1 MiB；必须为正数。</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxEventBytes"/> 非正数。</exception>
    public SseReader(int maxEventBytes = DefaultMaxEventBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEventBytes);
        _maxEventBytes = maxEventBytes;
    }

    /// <summary>单事件字节上限。</summary>
    public int MaxEventBytes => _maxEventBytes;

    /// <summary>是否已收到 <c>[DONE]</c> 结束标记。</summary>
    public bool IsDone => _isDone;

    /// <summary>喂入一段字节，返回本次新派发的 data 载荷（每个事件一条，可能为空列表）。</summary>
    /// <param name="chunk">新的字节片段，可以任意切分（含 UTF-8 多字节字符中间）。</param>
    /// <returns>本次新派发的载荷；<c>[DONE]</c> 也会作为载荷返回并置位 <see cref="IsDone"/>。</returns>
    /// <exception cref="ZhihuApiException">事件超过大小上限（<see cref="ErrorCodes.StreamInterrupted"/>）。</exception>
    public IReadOnlyList<string> Append(ReadOnlySpan<byte> chunk)
    {
        if (chunk.IsEmpty)
        {
            return Array.Empty<string>();
        }

        var offset = 0;
        if (!_bomChecked)
        {
            offset = ConsumeBomPrefix(chunk);
            if (!_bomChecked)
            {
                return FlushCompleted();
            }
        }

        for (var i = offset; i < chunk.Length; i++)
        {
            FeedByte(chunk[i]);
        }

        return FlushCompleted();
    }

    /// <summary>清空所有状态（未完成事件与未取走的结果都会丢弃），用于复用实例。</summary>
    public void Clear()
    {
        _completed.Clear();
        _lineLength = 0;
        _dataLength = 0;
        _hasDataField = false;
        _isDone = false;
        _pendingLineFeed = false;
        _bomChecked = false;
        _bomPendingLength = 0;
    }

    /// <summary>
    /// 通知流已结束：把缺少尾部空行的最后一个事件也派发出来，并返回剩余载荷。
    /// 正常 SSE 事件以空行结束；此方法用于容忍服务端直接关闭连接的情况。
    /// </summary>
    /// <returns>本次新派发的载荷（可能为空列表）。</returns>
    public IReadOnlyList<string> Complete()
    {
        if (!_bomChecked)
        {
            _bomChecked = true;
            ProcessBytes(_bomPending.AsSpan(0, _bomPendingLength));
            _bomPendingLength = 0;
        }

        if (_lineLength > 0)
        {
            CompleteLine();
        }

        if (_hasDataField)
        {
            DispatchEvent();
        }

        return FlushCompleted();
    }

    /// <summary>处理 BOM 前缀：返回应跳过（已消费）的字节数；返回 chunk.Length 表示仍在等更多字节。</summary>
    private int ConsumeBomPrefix(ReadOnlySpan<byte> chunk)
    {
        var take = Math.Min(3 - _bomPendingLength, chunk.Length);
        chunk[..take].CopyTo(_bomPending.AsSpan(_bomPendingLength));
        _bomPendingLength += take;

        var isBomPrefix = _bomPendingLength switch
        {
            1 => _bomPending[0] == Utf8Bom[0],
            2 => _bomPending[0] == Utf8Bom[0] && _bomPending[1] == Utf8Bom[1],
            _ => true,
        };

        if (!isBomPrefix || _bomPendingLength == 3)
        {
            _bomChecked = true;
            if (_bomPendingLength != 3 || !_bomPending.AsSpan().SequenceEqual(Utf8Bom))
            {
                ProcessBytes(_bomPending.AsSpan(0, _bomPendingLength));
            }

            _bomPendingLength = 0;
        }

        return take;
    }

    /// <summary>把字节序列逐个喂入行扫描器（用于 BOM 待定字节回填）。</summary>
    private void ProcessBytes(ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes)
        {
            FeedByte(value);
        }
    }

    /// <summary>单字节状态机：识别行结束符并累积当前行。</summary>
    private void FeedByte(byte value)
    {
        if (_pendingLineFeed)
        {
            _pendingLineFeed = false;
            if (value == Lf)
            {
                // CRLF 中的 LF：CR 已作为行结束符处理，跳过该字节。
                return;
            }
        }

        if (value is Lf or Cr)
        {
            CompleteLine();
            _pendingLineFeed = value == Cr;
            return;
        }

        if (_lineLength == _lineBuffer.Length)
        {
            GrowLineBuffer();
        }

        _lineBuffer[_lineLength++] = value;
        if (_lineLength > _maxEventBytes)
        {
            throw ZhihuApiException.StreamInterrupted($"SSE 单行超过 {_maxEventBytes} 字节上限。");
        }
    }

    /// <summary>处理一条完整行（不含行结束符）。</summary>
    private void CompleteLine()
    {
        var line = _lineBuffer.AsSpan(0, _lineLength);
        _lineLength = 0;

        if (line.IsEmpty)
        {
            DispatchEvent();
            return;
        }

        if (line[0] == Colon)
        {
            // SSE 注释行（: keep-alive 等），忽略。
            return;
        }

        var colon = line.IndexOf(Colon);
        var fieldName = colon < 0 ? line : line[..colon];
        var fieldValue = colon < 0 ? ReadOnlySpan<byte>.Empty : line[(colon + 1)..];
        if (!fieldValue.IsEmpty && fieldValue[0] == Space)
        {
            fieldValue = fieldValue[1..];
        }

        if (fieldName.SequenceEqual(DataField))
        {
            AppendData(fieldValue);
        }

        // id / event / retry 等字段对本客户端无用，按规范忽略。
    }

    /// <summary>把一行 data 值累积到当前事件（多行之间插入换行）。</summary>
    private void AppendData(ReadOnlySpan<byte> value)
    {
        if (_hasDataField)
        {
            AppendDataByte(Lf);
        }

        foreach (var item in value)
        {
            AppendDataByte(item);
        }

        _hasDataField = true;
    }

    /// <summary>追加一个事件数据字节，并做上限保护。</summary>
    private void AppendDataByte(byte value)
    {
        if (_dataLength == _dataBuffer.Length)
        {
            GrowDataBuffer();
        }

        _dataBuffer[_dataLength++] = value;
        if (_dataLength > _maxEventBytes)
        {
            throw ZhihuApiException.StreamInterrupted($"SSE 单事件超过 {_maxEventBytes} 字节上限。");
        }
    }

    /// <summary>空行派发事件：把累积的字节统一按 UTF-8 解码（保证跨 chunk 的多字节字符正确）。</summary>
    private void DispatchEvent()
    {
        if (!_hasDataField)
        {
            return;
        }

        var payload = Encoding.UTF8.GetString(_dataBuffer, 0, _dataLength);
        _dataLength = 0;
        _hasDataField = false;

        if (string.Equals(payload, "[DONE]", StringComparison.Ordinal))
        {
            _isDone = true;
        }

        _completed.Add(payload);
    }

    /// <summary>取走本次派发的载荷并清空缓冲，避免调用方拿到会被后续写入影响的数据。</summary>
    private IReadOnlyList<string> FlushCompleted()
    {
        if (_completed.Count == 0)
        {
            return Array.Empty<string>();
        }

        var result = _completed.ToArray();
        _completed.Clear();
        return result;
    }

    private void GrowLineBuffer()
    {
        var next = (int)Math.Min((long)_lineBuffer.Length * 2, _maxEventBytes + 1L);
        if (next <= _lineBuffer.Length)
        {
            throw ZhihuApiException.StreamInterrupted($"SSE 单行超过 {_maxEventBytes} 字节上限。");
        }

        Array.Resize(ref _lineBuffer, next);
    }

    private void GrowDataBuffer()
    {
        var next = (int)Math.Min((long)_dataBuffer.Length * 2, _maxEventBytes + 1L);
        if (next <= _dataBuffer.Length)
        {
            throw ZhihuApiException.StreamInterrupted($"SSE 单事件超过 {_maxEventBytes} 字节上限。");
        }

        Array.Resize(ref _dataBuffer, next);
    }
}
