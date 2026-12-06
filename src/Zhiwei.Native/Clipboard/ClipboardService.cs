using System.Diagnostics;
using System.Runtime.InteropServices;
using Zhiwei.Native.Input;
using Zhiwei.Native.Interop;

namespace Zhiwei.Native.Clipboard;

/// <summary>剪贴板兜底取词的结果状态。</summary>
public enum ClipboardCaptureStatus
{
    /// <summary>成功读取到选区文本（剪贴板已尽力还原）。</summary>
    Success = 0,

    /// <summary>剪贴板被占用（OpenClipboard 重试后仍失败）。</summary>
    ClipboardBusy = 1,

    /// <summary>Ctrl+Insert / Ctrl+C 之后剪贴板序列号没有变化，说明应用没有响应复制。</summary>
    CopyNotReceived = 2,

    /// <summary>复制后无法读取文本。</summary>
    ReadFailed = 3,

    /// <summary>复制成功但剪贴板里没有文本（例如复制的是图片）。</summary>
    SelectionEmpty = 4,
}

/// <summary>一次剪贴板兜底取词的结果；失败时携带状态与 Win32 错误码。</summary>
public sealed record ClipboardCaptureResult(
    ClipboardCaptureStatus Status,
    string Text,
    bool Restored,
    int BackupFormatCount,
    int Win32Error)
{
    public bool IsSuccess => Status == ClipboardCaptureStatus.Success;

    public static ClipboardCaptureResult Fail(
        ClipboardCaptureStatus status,
        int backupFormatCount,
        int win32Error) =>
        new(status, string.Empty, Restored: false, backupFormatCount, win32Error);
}

/// <summary>
/// 剪贴板兜底取词（docs/02 §4.6）：
/// 1) 备份当前剪贴板（文本/HTML/RTF 等全局内存格式尽量备份）；
/// 2) 发送 Ctrl+Insert，120ms 内轮询序列号；没变化再发 Ctrl+C；
/// 3) 读取 CF_UNICODETEXT（ANSI 兜底）；
/// 4) 若剪贴板仍是我们复制的内容，恢复备份；期间被别的程序改写则跳过恢复，避免覆盖用户新数据。
/// 所有时间常量按 docs/02 的 10ms 轮询 / 5×20ms 重试实现。
/// </summary>
public sealed class ClipboardService
{
    private const int OpenClipboardRetries = 5;
    private const int OpenClipboardRetryDelayMs = 20;
    private const int CopyWaitMs = 120;
    private const int CopyPollMs = 10;
    private const int MaxSnapshotBytes = 64 * 1024 * 1024;

    private readonly InputSimulator _input = new();

    /// <summary>执行一次“备份 → 复制 → 读取 → 恢复”，返回选区文本或失败状态。</summary>
    public ClipboardCaptureResult CaptureSelectionText()
    {
        // 1) 备份剪贴板（先备份再复制，失败也要尽量把原内容放回去）。
        if (!TryOpenClipboard(out var openError))
        {
            return ClipboardCaptureResult.Fail(ClipboardCaptureStatus.ClipboardBusy, 0, openError);
        }

        List<ClipboardEntry> backup;
        uint snapshotSequence;
        try
        {
            snapshotSequence = NativeMethods.GetClipboardSequenceNumber();
            backup = SnapshotClipboard();
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }

        // 2) Ctrl+Insert，失败再 Ctrl+C；用剪贴板序列号判断是否真的复制成功。
        var copied = TryCopy(CopyShortcut.CtrlInsert, out var copyError) ||
                     TryCopy(CopyShortcut.CtrlC, out copyError);
        if (!copied)
        {
            RestoreClipboardSnapshot(backup, snapshotSequence, out _);
            return ClipboardCaptureResult.Fail(ClipboardCaptureStatus.CopyNotReceived, backup.Count, copyError);
        }

        var sequenceAfterCopy = NativeMethods.GetClipboardSequenceNumber();

        // 3) 读取文本；失败也恢复。
        var read = TryReadText(out var text, out var readError);
        if (!read)
        {
            var restored = RestoreClipboardSnapshot(backup, sequenceAfterCopy, out var restoreError);
            return new ClipboardCaptureResult(
                ClipboardCaptureStatus.ReadFailed,
                string.Empty,
                restored,
                backup.Count,
                restoreError != 0 ? restoreError : readError);
        }

        if (string.IsNullOrEmpty(text))
        {
            var restored = RestoreClipboardSnapshot(backup, sequenceAfterCopy, out var restoreError);
            return new ClipboardCaptureResult(
                ClipboardCaptureStatus.SelectionEmpty,
                string.Empty,
                restored,
                backup.Count,
                restoreError);
        }

        // 4) 只在“剪贴板还是我们复制的内容”时才恢复，避免覆盖用户期间复制的新内容。
        var restoredOk = RestoreClipboardSnapshot(backup, sequenceAfterCopy, out var lastError);
        return new ClipboardCaptureResult(ClipboardCaptureStatus.Success, text, restoredOk, backup.Count, lastError);
    }

    private bool TryCopy(CopyShortcut shortcut, out int win32Error)
    {
        win32Error = 0;
        var before = NativeMethods.GetClipboardSequenceNumber();
        var sent = shortcut == CopyShortcut.CtrlInsert
            ? _input.TrySendCtrlInsert()
            : _input.TrySendCtrlC();
        if (!sent)
        {
            win32Error = _input.LastError;
            return false;
        }

        var deadline = Environment.TickCount64 + CopyWaitMs;
        while (Environment.TickCount64 < deadline)
        {
            if (NativeMethods.GetClipboardSequenceNumber() != before)
            {
                return true;
            }

            Thread.Sleep(CopyPollMs);
        }

        return false;
    }

    private static bool TryReadText(out string text, out int win32Error)
    {
        win32Error = 0;
        text = string.Empty;
        if (!TryOpenClipboard(out win32Error))
        {
            return false;
        }

        try
        {
            var unicodeHandle = NativeMethods.GetClipboardData(NativeMethods.CfUnicodeText);
            if (unicodeHandle != 0)
            {
                if (!TryReadHandleText(unicodeHandle, unicode: true, out text, out win32Error))
                {
                    return false;
                }

                return true;
            }

            var ansiHandle = NativeMethods.GetClipboardData(NativeMethods.CfText);
            if (ansiHandle != 0)
            {
                if (!TryReadHandleText(ansiHandle, unicode: false, out text, out win32Error))
                {
                    return false;
                }

                return true;
            }

            win32Error = Marshal.GetLastWin32Error();
            return false;
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    private static bool TryReadHandleText(nint handle, bool unicode, out string text, out int win32Error)
    {
        win32Error = 0;
        text = string.Empty;
        var pointer = NativeMethods.GlobalLock(handle);
        if (pointer == 0)
        {
            win32Error = Marshal.GetLastWin32Error();
            return false;
        }

        try
        {
            text = unicode
                ? Marshal.PtrToStringUni(pointer) ?? string.Empty
                : Marshal.PtrToStringAnsi(pointer) ?? string.Empty;
        }
        finally
        {
            NativeMethods.GlobalUnlock(handle);
        }

        return true;
    }

    private static List<ClipboardEntry> SnapshotClipboard()
    {
        var entries = new List<ClipboardEntry>();
        uint format = 0;
        while ((format = NativeMethods.EnumClipboardFormats(format)) != 0)
        {
            if (IsHandleFormat(format))
            {
                // GDI 句柄类格式（位图/调色板/图元文件）不做字节拷贝，避免误用 GlobalSize。
                continue;
            }

            var handle = NativeMethods.GetClipboardData(format);
            if (handle == 0)
            {
                continue;
            }

            var size = NativeMethods.GlobalSize(handle);
            if (size == 0 || size > MaxSnapshotBytes)
            {
                continue;
            }

            var pointer = NativeMethods.GlobalLock(handle);
            if (pointer == 0)
            {
                continue;
            }

            try
            {
                var bytes = new byte[(int)size];
                Marshal.Copy(pointer, bytes, 0, bytes.Length);
                entries.Add(new ClipboardEntry(format, bytes));
            }
            finally
            {
                NativeMethods.GlobalUnlock(handle);
            }
        }

        return entries;
    }

    private static bool RestoreClipboardSnapshot(
        List<ClipboardEntry> backup,
        uint expectedSequence,
        out int win32Error)
    {
        win32Error = 0;
        if (NativeMethods.GetClipboardSequenceNumber() != expectedSequence)
        {
            // 采集期间用户又复制了别的内容：不还原，避免覆盖新数据。
            Trace.TraceWarning("clipboard: 序列号已变化，跳过恢复以避免覆盖用户新内容。");
            return false;
        }

        if (!TryOpenClipboard(out win32Error))
        {
            return false;
        }

        try
        {
            if (backup.Count == 0)
            {
                // 原本剪贴板为空：清掉我们复制进去的内容。
                return NativeMethods.EmptyClipboard();
            }

            if (!NativeMethods.EmptyClipboard())
            {
                win32Error = Marshal.GetLastWin32Error();
                return false;
            }

            foreach (var entry in backup)
            {
                var handle = NativeMethods.GlobalAlloc(NativeMethods.GmemMoveable, (nuint)entry.Data.Length);
                if (handle == 0)
                {
                    win32Error = Marshal.GetLastWin32Error();
                    return false;
                }

                var pointer = NativeMethods.GlobalLock(handle);
                if (pointer == 0)
                {
                    win32Error = Marshal.GetLastWin32Error();
                    NativeMethods.GlobalFree(handle);
                    return false;
                }

                Marshal.Copy(entry.Data, 0, pointer, entry.Data.Length);
                NativeMethods.GlobalUnlock(handle);

                if (NativeMethods.SetClipboardData(entry.Format, handle) == 0)
                {
                    win32Error = Marshal.GetLastWin32Error();
                    NativeMethods.GlobalFree(handle);
                    return false;
                }
            }

            return true;
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    /// <summary>
    /// 把文本写入剪贴板（CF_UNICODETEXT）。用于「复制」按钮；失败时返回 false 并给出 Win32 错误码。
    /// 只写不读，不触发任何取词逻辑。
    /// </summary>
    public bool TryPutText(string text, out int win32Error)
    {
        win32Error = 0;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        if (!TryOpenClipboard(out win32Error))
        {
            return false;
        }

        try
        {
            if (!NativeMethods.EmptyClipboard())
            {
                win32Error = Marshal.GetLastWin32Error();
                return false;
            }

            // CF_UNICODETEXT 需要以 UTF-16（含结尾 NUL）放入可移动全局内存。
            var bytes = System.Text.Encoding.Unicode.GetBytes(text + "\0");
            var handle = NativeMethods.GlobalAlloc(NativeMethods.GmemMoveable, (nuint)bytes.Length);
            if (handle == 0)
            {
                win32Error = Marshal.GetLastWin32Error();
                return false;
            }

            var pointer = NativeMethods.GlobalLock(handle);
            if (pointer == 0)
            {
                win32Error = Marshal.GetLastWin32Error();
                NativeMethods.GlobalFree(handle);
                return false;
            }

            try
            {
                Marshal.Copy(bytes, 0, pointer, bytes.Length);
            }
            finally
            {
                NativeMethods.GlobalUnlock(handle);
            }

            if (NativeMethods.SetClipboardData(NativeMethods.CfUnicodeText, handle) == 0)
            {
                win32Error = Marshal.GetLastWin32Error();
                NativeMethods.GlobalFree(handle);
                return false;
            }

            return true;
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    private static bool TryOpenClipboard(out int win32Error)
    {
        for (var attempt = 0; attempt < OpenClipboardRetries; attempt++)
        {
            if (NativeMethods.OpenClipboard(0))
            {
                win32Error = 0;
                return true;
            }

            if (attempt < OpenClipboardRetries - 1)
            {
                Thread.Sleep(OpenClipboardRetryDelayMs);
            }
        }

        win32Error = Marshal.GetLastWin32Error();
        return false;
    }

    /// <summary>GDI/所有者绘制类格式不是全局内存句柄，跳过备份。</summary>
    private static bool IsHandleFormat(uint format) => format switch
    {
        NativeMethods.CfBitmap => true,
        NativeMethods.CfMetafilePict => true,
        NativeMethods.CfEnhancedMetafile => true,
        NativeMethods.CfOwnerDisplay => true,
        NativeMethods.CfDspBitmap => true,
        NativeMethods.CfDspMetafilePict => true,
        NativeMethods.CfDspEnhancedMetafile => true,
        >= NativeMethods.CfGdiObjFirst and <= NativeMethods.CfGdiObjLast => true,
        _ => false,
    };

    private enum CopyShortcut
    {
        CtrlInsert,
        CtrlC,
    }

    private readonly record struct ClipboardEntry(uint Format, byte[] Data);
}
