using System.Text;

namespace Zhiwei.Tools.EcdictImport;

/// <summary>
/// 最小 CSV 读取器（RFC 4180 风格）：支持双引号包裹字段、字段内逗号/换行、"" 转义。
/// 采用流式逐字符读取，避免把整份 ECDICT（70MB+）读进内存。
/// </summary>
internal sealed class CsvRecordReader
{
    private readonly TextReader _reader;
    private readonly StringBuilder _field = new(128);
    private readonly List<string> _fields = new(16);

    /// <param name="reader">已按 UTF-8 打开的文本读取器。</param>
    internal CsvRecordReader(TextReader reader)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
    }

    /// <summary>
    /// 读取下一条记录；文件结束返回 null。返回的列表在下次调用时会被复用，调用方需立即消费。
    /// </summary>
    internal IReadOnlyList<string>? ReadRecord()
    {
        _field.Clear();
        _fields.Clear();

        var inQuotes = false;
        var sawChar = false;

        while (true)
        {
            var value = _reader.Read();
            if (value < 0)
            {
                if (!sawChar && _fields.Count == 0 && _field.Length == 0)
                {
                    return null;
                }

                _fields.Add(_field.ToString());
                return _fields;
            }

            sawChar = true;
            var ch = (char)value;
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (_reader.Peek() == '"')
                    {
                        _reader.Read();
                        _field.Append('"');
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    _field.Append(ch);
                }

                continue;
            }

            switch (ch)
            {
                case '"':
                    // 字段开头的引号进入引用模式；字段中间的引号按字面量处理（宽容解析）。
                    if (_field.Length == 0)
                    {
                        inQuotes = true;
                    }
                    else
                    {
                        _field.Append(ch);
                    }

                    break;

                case ',':
                    _fields.Add(_field.ToString());
                    _field.Clear();
                    break;

                case '\r':
                    if (_reader.Peek() == '\n')
                    {
                        _reader.Read();
                    }

                    _fields.Add(_field.ToString());
                    return _fields;

                case '\n':
                    _fields.Add(_field.ToString());
                    return _fields;

                default:
                    _field.Append(ch);
                    break;
            }
        }
    }
}
