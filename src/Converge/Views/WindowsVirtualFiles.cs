using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;
using Converge.Sessions;
using Serilog;

namespace Converge.Views;

// Files copied on a remote desktop, put on the Windows clipboard as virtual files
// (Decisions.md: Remote clipboard, files from the remote): Explorer sees their names
// and sizes at once, and pulls each file's contents through the session only when it
// pastes, with its own progress - mstsc's way. Nothing crosses unless it is pasted.
//
// The clipboard object lives on a thread of its own: Explorer's calls arrive there,
// and a read waits there for the remote, so a large paste never stalls Converge's
// window. Windows only.
internal static partial class WindowsVirtualFiles
{
    private static readonly StrategyBasedComWrappers Wrappers = new();
    private static readonly BlockingCollection<Action> Work = new();
    private static Thread? _thread;
    private static uint _threadId;

    public static void Set(RemoteFileList list)
    {
        if (!OperatingSystem.IsWindows())
            return;
        Start();
        Work.Add(() =>
        {
            var data = new VirtualFileData(list);
            var unknown = Wrappers.GetOrCreateComInterfaceForObject(data, CreateComInterfaceFlags.None);
            try
            {
                var iid = typeof(IComDataObject).GUID;
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in iid, out var dataObject));
                try
                {
                    Marshal.ThrowExceptionForHR(Native.OleSetClipboard(dataObject));
                }
                finally
                {
                    Marshal.Release(dataObject);
                }
                Log.Debug("Clipboard: {Count} files from the remote offered to Windows as virtual files", list.Files.Count);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Putting the remote's files on the Windows clipboard failed");
            }
            finally
            {
                Marshal.Release(unknown);
            }
        });
        Native.PostThreadMessageW(_threadId, Native.WM_APP, 0, 0);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void Start()
    {
        if (_thread is not null)
            return;
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            Native.OleInitialize(0);
            _threadId = Native.GetCurrentThreadId();
            // Make the message queue before anyone posts to it
            Native.PeekMessageW(out _, 0, 0, 0, 0);
            ready.Set();
            while (Native.GetMessageW(out var message, 0, 0, 0) > 0)
            {
                while (Work.TryTake(out var action))
                    action();
                Native.TranslateMessage(in message);
                Native.DispatchMessageW(in message);
            }
        })
        {
            IsBackground = true,
            Name = "Converge clipboard",
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
    }

    // The data object Explorer reads: the file list (FileGroupDescriptorW), each
    // file's contents as a stream (FileContents, by index), and "copy" as the
    // preferred effect
    [GeneratedComClass]
    internal sealed unsafe partial class VirtualFileData(RemoteFileList list) : IComDataObject
    {
        private static readonly ushort Descriptor = (ushort)Native.RegisterClipboardFormatW("FileGroupDescriptorW");
        private static readonly ushort Contents = (ushort)Native.RegisterClipboardFormatW("FileContents");
        private static readonly ushort DropEffect = (ushort)Native.RegisterClipboardFormatW("Preferred DropEffect");

        private const int S_OK = 0, E_NOTIMPL = unchecked((int)0x80004001), E_FAIL = unchecked((int)0x80004005);
        private const int DV_E_FORMATETC = unchecked((int)0x80040064), DV_E_LINDEX = unchecked((int)0x80040068);
        private const int OLE_E_ADVISENOTSUPPORTED = unchecked((int)0x80040003);
        private const uint TYMED_HGLOBAL = 1, TYMED_ISTREAM = 4;

        public int GetData(FORMATETC* format, STGMEDIUM* medium)
        {
            try
            {
                *medium = default;
                if (format->cfFormat == Descriptor && (format->tymed & TYMED_HGLOBAL) != 0)
                {
                    medium->tymed = TYMED_HGLOBAL;
                    medium->unionmember = FileGroupDescriptor();
                    return S_OK;
                }
                if (format->cfFormat == DropEffect && (format->tymed & TYMED_HGLOBAL) != 0)
                {
                    medium->tymed = TYMED_HGLOBAL;
                    medium->unionmember = Global(BitConverter.GetBytes(1u)); // DROPEFFECT_COPY
                    return S_OK;
                }
                if (format->cfFormat == Contents && (format->tymed & TYMED_ISTREAM) != 0)
                {
                    var index = format->lindex;
                    if (index < 0 || index >= list.Files.Count || list.Files[index].IsFolder)
                        return DV_E_LINDEX;
                    Log.Debug("Clipboard: Explorer pastes {File} from the remote", list.Files[index].PathInCollection);
                    var stream = new RemoteFileStream(list, index);
                    var unknown = Wrappers.GetOrCreateComInterfaceForObject(stream, CreateComInterfaceFlags.None);
                    var iid = typeof(IComStream).GUID;
                    var hr = Marshal.QueryInterface(unknown, in iid, out var pointer);
                    Marshal.Release(unknown);
                    if (hr != S_OK)
                        return hr;
                    medium->tymed = TYMED_ISTREAM;
                    medium->unionmember = pointer;
                    return S_OK;
                }
                return DV_E_FORMATETC;
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Clipboard: giving Explorer the remote's files failed");
                return E_FAIL;
            }
        }

        public int GetDataHere(FORMATETC* format, STGMEDIUM* medium) => E_NOTIMPL;

        public int QueryGetData(FORMATETC* format)
        {
            if ((format->cfFormat == Descriptor || format->cfFormat == DropEffect) && (format->tymed & TYMED_HGLOBAL) != 0)
                return S_OK;
            if (format->cfFormat == Contents && (format->tymed & TYMED_ISTREAM) != 0)
                return S_OK;
            return DV_E_FORMATETC;
        }

        public int GetCanonicalFormatEtc(FORMATETC* formatIn, FORMATETC* formatOut) => E_NOTIMPL;

        // Explorer reports back what it did ("Performed DropEffect" and the like):
        // accepted and let go
        public int SetData(FORMATETC* format, STGMEDIUM* medium, int release)
        {
            if (release != 0)
                Native.ReleaseStgMedium(medium);
            return S_OK;
        }

        public int EnumFormatEtc(uint direction, nint* enumerator)
        {
            *enumerator = 0;
            if (direction != 1) // DATADIR_GET
                return E_NOTIMPL;
            var formats = stackalloc FORMATETC[3];
            formats[0] = new FORMATETC { cfFormat = Descriptor, dwAspect = 1, lindex = -1, tymed = TYMED_HGLOBAL };
            formats[1] = new FORMATETC { cfFormat = Contents, dwAspect = 1, lindex = -1, tymed = TYMED_ISTREAM };
            formats[2] = new FORMATETC { cfFormat = DropEffect, dwAspect = 1, lindex = -1, tymed = TYMED_HGLOBAL };
            return Native.SHCreateStdEnumFmtEtc(3, formats, enumerator);
        }

        public int DAdvise(FORMATETC* format, uint advf, nint sink, uint* connection) => OLE_E_ADVISENOTSUPPORTED;

        public int DUnadvise(uint connection) => OLE_E_ADVISENOTSUPPORTED;

        public int EnumDAdvise(nint* enumerator) => OLE_E_ADVISENOTSUPPORTED;

        // FILEGROUPDESCRIPTORW: a count, then one 592-byte FILEDESCRIPTORW per entry
        private nint FileGroupDescriptor()
        {
            const int size = 592;
            var bytes = new byte[4 + size * list.Files.Count];
            BitConverter.TryWriteBytes(bytes.AsSpan(0), list.Files.Count);
            for (var i = 0; i < list.Files.Count; i++)
            {
                var file = list.Files[i];
                var d = bytes.AsSpan(4 + i * size, size);
                // FD_ATTRIBUTES | FD_UNICODE | FD_PROGRESSUI, the size and write time
                // when the remote gave them
                uint flags = 0x4 | 0x80000000 | 0x4000;
                BitConverter.TryWriteBytes(d[36..], file.IsFolder ? 0x10u : 0x80u); // dwFileAttributes
                if (file.LastWriteFileTime > 0)
                {
                    flags |= 0x20; // FD_WRITESTIME
                    BitConverter.TryWriteBytes(d[56..], file.LastWriteFileTime); // ftLastWriteTime
                }
                if (!file.IsFolder && file.Size >= 0)
                {
                    flags |= 0x40; // FD_FILESIZE
                    BitConverter.TryWriteBytes(d[64..], (uint)(file.Size >> 32)); // nFileSizeHigh
                    BitConverter.TryWriteBytes(d[68..], (uint)file.Size);         // nFileSizeLow
                }
                BitConverter.TryWriteBytes(d, flags);
                var name = file.PathInCollection;
                if (name.Length > 259)
                    name = name[..259];
                System.Text.Encoding.Unicode.GetBytes(name).CopyTo(d[72..]); // cFileName
            }
            return Global(bytes);
        }

        private static nint Global(byte[] bytes)
        {
            var handle = Native.GlobalAlloc(0x0042, (nuint)bytes.Length); // GMEM_MOVEABLE | GMEM_ZEROINIT
            if (handle == 0)
                throw new OutOfMemoryException();
            var pointer = Native.GlobalLock(handle);
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
            Native.GlobalUnlock(handle);
            return handle;
        }
    }

    // One remote file as a stream Explorer reads from. Reads wait on this thread for
    // the remote's answer.
    [GeneratedComClass]
    internal sealed unsafe partial class RemoteFileStream(RemoteFileList list, int index) : IComStream
    {
        private const int S_OK = 0, S_FALSE = 1, E_NOTIMPL = unchecked((int)0x80004001);
        private const int STG_E_READFAULT = unchecked((int)0x8003001E), STG_E_INVALIDFUNCTION = unchecked((int)0x80030001);
        private const int STG_E_ACCESSDENIED = unchecked((int)0x80030005);

        private readonly RemoteFile _file = list.Files[index];
        private long _position;

        public int Read(byte* buffer, uint count, uint* read)
        {
            uint total = 0;
            try
            {
                while (total < count)
                {
                    var wanted = (int)Math.Min(count - total, 1u << 20);
                    if (_file.Size >= 0)
                        wanted = (int)Math.Min(wanted, Math.Max(0, _file.Size - _position));
                    if (wanted == 0)
                        break;
                    var chunk = new byte[wanted];
                    var got = list.Source.ReadAsync(list, index, _position, chunk, CancellationToken.None).GetAwaiter().GetResult();
                    if (got == 0)
                        break;
                    new Span<byte>(chunk, 0, got).CopyTo(new Span<byte>(buffer + total, got));
                    total += (uint)got;
                    _position += got;
                }
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Clipboard: reading {File} from the remote for Explorer failed", _file.Name);
                if (read is not null)
                    *read = total;
                return STG_E_READFAULT;
            }
            if (read is not null)
                *read = total;
            return total == count ? S_OK : S_FALSE;
        }

        public int Write(byte* buffer, uint count, uint* written) => STG_E_ACCESSDENIED;

        public int Seek(long move, uint origin, ulong* newPosition)
        {
            var target = origin switch
            {
                0 => move,                                      // STREAM_SEEK_SET
                1 => _position + move,                          // STREAM_SEEK_CUR
                2 when _file.Size >= 0 => _file.Size + move,    // STREAM_SEEK_END
                _ => -1,
            };
            if (target < 0)
                return STG_E_INVALIDFUNCTION;
            _position = target;
            if (newPosition is not null)
                *newPosition = (ulong)target;
            return S_OK;
        }

        public int SetSize(ulong size) => E_NOTIMPL;

        public int CopyTo(nint stream, ulong count, ulong* read, ulong* written) => E_NOTIMPL;

        public int Commit(uint flags) => S_OK;

        public int Revert() => S_OK;

        public int LockRegion(ulong offset, ulong count, uint type) => STG_E_INVALIDFUNCTION;

        public int UnlockRegion(ulong offset, ulong count, uint type) => STG_E_INVALIDFUNCTION;

        public int Stat(STATSTG* stat, uint flag)
        {
            *stat = default;
            stat->type = 2; // STGTY_STREAM
            stat->cbSize = _file.Size >= 0 ? (ulong)_file.Size : 0;
            stat->mtime = _file.LastWriteFileTime;
            if (flag != 1) // STATFLAG_NONAME
                stat->pwcsName = Marshal.StringToCoTaskMemUni(_file.Name);
            return S_OK;
        }

        public int Clone(nint* stream)
        {
            *stream = 0;
            return E_NOTIMPL;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct FORMATETC
    {
        public ushort cfFormat;
        public nint ptd;
        public uint dwAspect;
        public int lindex;
        public uint tymed;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct STGMEDIUM
    {
        public uint tymed;
        public nint unionmember;
        public nint pUnkForRelease;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct STATSTG
    {
        public nint pwcsName;
        public uint type;
        public ulong cbSize;
        public long mtime;
        public long ctime;
        public long atime;
        public uint grfMode;
        public uint grfLocksSupported;
        public Guid clsid;
        public uint grfStateBits;
        public uint reserved;
    }

    private static unsafe partial class Native
    {
        public const uint WM_APP = 0x8000;

        [StructLayout(LayoutKind.Sequential)]
        public struct MSG
        {
            public nint hwnd;
            public uint message;
            public nint wParam;
            public nint lParam;
            public uint time;
            public int x;
            public int y;
            public uint lPrivate;
        }

        [LibraryImport("ole32.dll")]
        public static partial int OleInitialize(nint reserved);

        [LibraryImport("ole32.dll")]
        public static partial int OleSetClipboard(nint dataObject);

        [LibraryImport("ole32.dll")]
        public static partial void ReleaseStgMedium(STGMEDIUM* medium);

        [LibraryImport("shell32.dll")]
        public static partial int SHCreateStdEnumFmtEtc(uint count, FORMATETC* formats, nint* enumerator);

        [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
        public static partial uint RegisterClipboardFormatW(string name);

        [LibraryImport("kernel32.dll")]
        public static partial nint GlobalAlloc(uint flags, nuint bytes);

        [LibraryImport("kernel32.dll")]
        public static partial nint GlobalLock(nint handle);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool GlobalUnlock(nint handle);

        [LibraryImport("kernel32.dll")]
        public static partial uint GetCurrentThreadId();

        [LibraryImport("user32.dll")]
        public static partial int GetMessageW(out MSG message, nint window, uint filterMin, uint filterMax);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool PeekMessageW(out MSG message, nint window, uint filterMin, uint filterMax, uint remove);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool TranslateMessage(in MSG message);

        [LibraryImport("user32.dll")]
        public static partial nint DispatchMessageW(in MSG message);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool PostThreadMessageW(uint thread, uint message, nint wParam, nint lParam);
    }
}

// OLE's IDataObject and IStream, as source-generated COM interfaces
[GeneratedComInterface]
[Guid("0000010e-0000-0000-C000-000000000046")]
internal unsafe partial interface IComDataObject
{
    [PreserveSig] int GetData(WindowsVirtualFiles.FORMATETC* format, WindowsVirtualFiles.STGMEDIUM* medium);
    [PreserveSig] int GetDataHere(WindowsVirtualFiles.FORMATETC* format, WindowsVirtualFiles.STGMEDIUM* medium);
    [PreserveSig] int QueryGetData(WindowsVirtualFiles.FORMATETC* format);
    [PreserveSig] int GetCanonicalFormatEtc(WindowsVirtualFiles.FORMATETC* formatIn, WindowsVirtualFiles.FORMATETC* formatOut);
    [PreserveSig] int SetData(WindowsVirtualFiles.FORMATETC* format, WindowsVirtualFiles.STGMEDIUM* medium, int release);
    [PreserveSig] int EnumFormatEtc(uint direction, nint* enumerator);
    [PreserveSig] int DAdvise(WindowsVirtualFiles.FORMATETC* format, uint advf, nint sink, uint* connection);
    [PreserveSig] int DUnadvise(uint connection);
    [PreserveSig] int EnumDAdvise(nint* enumerator);
}

[GeneratedComInterface]
[Guid("0c733a30-2a1c-11ce-ade5-00aa0044773d")]
internal unsafe partial interface IComSequentialStream
{
    [PreserveSig] int Read(byte* buffer, uint count, uint* read);
    [PreserveSig] int Write(byte* buffer, uint count, uint* written);
}

[GeneratedComInterface]
[Guid("0000000c-0000-0000-C000-000000000046")]
internal unsafe partial interface IComStream : IComSequentialStream
{
    [PreserveSig] int Seek(long move, uint origin, ulong* newPosition);
    [PreserveSig] int SetSize(ulong size);
    [PreserveSig] int CopyTo(nint stream, ulong count, ulong* read, ulong* written);
    [PreserveSig] int Commit(uint flags);
    [PreserveSig] int Revert();
    [PreserveSig] int LockRegion(ulong offset, ulong count, uint type);
    [PreserveSig] int UnlockRegion(ulong offset, ulong count, uint type);
    [PreserveSig] int Stat(WindowsVirtualFiles.STATSTG* stat, uint flag);
    [PreserveSig] int Clone(nint* stream);
}
