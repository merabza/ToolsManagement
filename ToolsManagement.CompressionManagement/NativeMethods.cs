using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace ToolsManagement.CompressionManagement;

//Linux-ის open, openat და statx (glibc 2.28-დან). ფაილი ან ფოლდერი ისე იხსნება, რომ სიმბოლურ ბმულს არ მიჰყვება
//(O_NOFOLLOW) და FIFO-ს არ ელოდება (O_NONBLOCK), მისი ტიპი კი უკვე გახსნილზე მოწმდება, ამიტომ შემოწმებასა და გახსნას
//შორის ფაილის ჩანაცვლება ვეღარაფერს ცვლის
[SupportedOSPlatform("linux")]
internal static class NativeMethods
{
    internal const int ErrorNoEntry = 2; //ENOENT
    internal const int ErrorNoDevice = 6; //ENXIO: სოკეტი ან მოწყობილობა, რომელსაც დრაივერი არ აქვს
    internal const int ErrorTooManyLinks = 40; //ELOOP: O_NOFOLLOW-ით გახსნილი სიმბოლური ბმული

    internal const int TypeFolder = 0x4000; //S_IFDIR
    internal const int TypeRegularFile = 0x8000; //S_IFREG
    internal const int TypeSymbolicLink = 0xA000; //S_IFLNK
    private const int TypeMask = 0xF000; //S_IFMT

    private const int EmptyPath = 0x1000; //AT_EMPTY_PATH
    private const uint StatxType = 0x1; //STATX_TYPE
    private const int StatxSize = 256; //sizeof(struct statx)
    private const int StatxModeOffset = 28; //offsetof(struct statx, stx_mode)

    private const int ReadOnly = 0; //O_RDONLY
    private const int NoControllingTerminal = 0x100; //O_NOCTTY
    private const int NonBlocking = 0x800; //O_NONBLOCK
    private const int CloseOnExec = 0x80000; //O_CLOEXEC
    private const int PathOnly = 0x200000; //O_PATH

    //O_NOFOLLOW არქიტექტურის მიხედვით განსხვავდება
    private static int NoFollow =>
        RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 or Architecture.X86 => 0x20000,
            Architecture.Arm64 or Architecture.Arm => 0x8000,
            _ => throw new PlatformNotSupportedException(
                $"O_NOFOLLOW is not known for {RuntimeInformation.ProcessArchitecture}")
        };

    //ფაილური სისტემის ძირი: მისგან იწყება გზის ფოლდერ-ფოლდერ გახსნა
    internal static SafeFileHandle? OpenRoot(out int error)
    {
        return ToHandle(Open(Utf8("/"), PathOnly | CloseOnExec), out error);
    }

    //გზის ფოლდერი მხოლოდ მასში გასავლელად (O_PATH). ბმულზე ბმული თვითონ იხსნება, ამიტომ ტიპი შემდეგ მოწმდება
    internal static SafeFileHandle? OpenPathOnly(SafeFileHandle folder, string name, out int error)
    {
        return ToHandle(OpenAt(folder, Utf8(name), PathOnly | NoFollow | CloseOnExec), out error);
    }

    //ფოლდერის ელემენტი წასაკითხად
    internal static SafeFileHandle? OpenForReading(SafeFileHandle folder, string name, out int error)
    {
        return ToHandle(
            OpenAt(folder, Utf8(name), ReadOnly | NoFollow | NonBlocking | NoControllingTerminal | CloseOnExec),
            out error);
    }

    //გახსნილის ტიპი: S_IFMT-ის ბიტები
    internal static bool TryGetFileType(SafeFileHandle file, out int fileType, out int error)
    {
        byte[] statx = new byte[StatxSize];
        if (Statx(file, Utf8(string.Empty), EmptyPath, StatxType, statx) != 0)
        {
            fileType = 0;
            error = Marshal.GetLastPInvokeError();
            return false;
        }

        fileType = BitConverter.ToUInt16(statx, StatxModeOffset) & TypeMask;
        error = 0;
        return true;
    }

    private static SafeFileHandle? ToHandle(int descriptor, out int error)
    {
        if (descriptor < 0)
        {
            error = Marshal.GetLastPInvokeError();
            return null;
        }

        error = 0;
        return new SafeFileHandle(descriptor, true);
    }

    //C-ის სტრიქონი: UTF-8, ბოლოში ნულით
    private static byte[] Utf8(string text)
    {
        return Encoding.UTF8.GetBytes(text + '\0');
    }

    [DllImport("libc", EntryPoint = "open", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Open(byte[] path, int flags);

    [DllImport("libc", EntryPoint = "openat", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int OpenAt(SafeFileHandle folder, byte[] path, int flags);

    [DllImport("libc", EntryPoint = "statx", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Statx(SafeFileHandle file, byte[] path, int flags, uint mask, [Out] byte[] buffer);
}
