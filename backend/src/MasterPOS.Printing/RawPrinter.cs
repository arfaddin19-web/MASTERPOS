using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace MasterPOS.Printing;

/// <summary>Sends raw bytes to an installed Windows printer on the same machine
/// (the API process runs locally per client, so the printer is on this box or
/// reachable as a Windows UNC printer). P/Invokes winspool.drv directly —
/// "RAW" datatype, so whatever bytes we hand over are what the driver sends to
/// the device. This is how an ESC/POS thermal printer gets its slips without a
/// browser print dialog anywhere in the path.</summary>
public sealed class RawPrinter
{
    private const uint PRINTER_ENUM_LOCAL = 0x00000002;
    private const uint PRINTER_ENUM_CONNECTIONS = 0x00000004;
    private const int ERROR_INSUFFICIENT_BUFFER = 122;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PRINTER_INFO_1W
    {
        public uint Flags;
        public string pDescription;
        public string pName;
        public string pComment;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DOC_INFO_1
    {
        public string pDocName;
        public string? pOutputFile;
        public string pDatatype;
    }

    [DllImport("winspool.drv", EntryPoint = "EnumPrintersW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool EnumPrintersW(uint flags, string? name, uint level,
        IntPtr pPrinterEnum, uint cbBuf, out uint pcbNeeded, out uint pcReturned);

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool OpenPrinterW(string pPrinterName, out IntPtr phPrinter, IntPtr pDefault);

    [DllImport("winspool.drv", EntryPoint = "ClosePrinter", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", EntryPoint = "StartDocPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint StartDocPrinterW(IntPtr hPrinter, uint level, ref DOC_INFO_1 pDocInfo);

    [DllImport("winspool.drv", EntryPoint = "EndDocPrinter", SetLastError = true)]
    private static extern bool EndDocPrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", EntryPoint = "StartPagePrinter", SetLastError = true)]
    private static extern bool StartPagePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", EntryPoint = "EndPagePrinter", SetLastError = true)]
    private static extern bool EndPagePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", EntryPoint = "WritePrinter", SetLastError = true)]
    private static extern bool WritePrinter(IntPtr hPrinter, byte[] pBytes, uint dwCount, out uint pcWritten);

    [DllImport("winspool.drv", EntryPoint = "GetDefaultPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool GetDefaultPrinterW(StringBuilder pszBuffer, ref uint pcchBuffer);

    /// <summary>Names of every locally installed / user-connected printer, and
    /// the current Windows default (null when the machine has none).</summary>
    public IReadOnlyList<string> List(int slotLimit = 256)
    {
        var names = new List<string>();
        var needed = 0u;
        if (!EnumPrintersW(PRINTER_ENUM_LOCAL | PRINTER_ENUM_CONNECTIONS, null, 1,
            IntPtr.Zero, 0, out needed, out _))
        {
            var err = Marshal.GetLastWin32Error();
            if (err != ERROR_INSUFFICIENT_BUFFER || needed == 0)
                return names;
        }

        var buffer = Marshal.AllocHGlobal((int)needed);
        try
        {
            if (!EnumPrintersW(PRINTER_ENUM_LOCAL | PRINTER_ENUM_CONNECTIONS, null, 1,
                buffer, needed, out _, out var returned))
                return names;

            var stride = Marshal.SizeOf<PRINTER_INFO_1W>();
            for (var i = 0; i < (int)Math.Min(returned, (uint)slotLimit); i++)
            {
                var info = Marshal.PtrToStructure<PRINTER_INFO_1W>(IntPtr.Add(buffer, i * stride));
                if (!string.IsNullOrWhiteSpace(info.pName))
                    names.Add(info.pName);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return names
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public string? Default()
    {
        var sb = new StringBuilder(2048);
        var size = (uint)sb.Capacity;
        return GetDefaultPrinterW(sb, ref size) ? sb.ToString() : null;
    }

    /// <summary>Resolves which printer a job should go to. When no printer is
    /// named the Windows default is used; throws a friendly error when that
    /// would print nothing anywhere.</summary>
    public string Resolve(string? printerName)
    {
        if (!string.IsNullOrWhiteSpace(printerName))
        {
            var installed = List();
            var match = installed.FirstOrDefault(p => p.Equals(printerName, StringComparison.OrdinalIgnoreCase));
            if (match is null)
                throw new InvalidOperationException($"Printer \"{printerName}\" is not installed on this machine.");
            return match;
        }

        var def = Default();
        if (def is null)
            throw new InvalidOperationException(
                "No printer is set as the Windows default, and none was requested. Set a default printer on this machine.");
        return def;
    }

    /// <summary>Sends pre-composed raw bytes (already an ESC/POS stream) to the
    /// printer with a RAW datatype — the driver hands them straight to the
    /// device without interpreting them.</summary>
    public void SendRaw(string printerName, string docName, byte[] data)
    {
        if (!OpenPrinterW(printerName, out var hPrinter, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"Could not open the printer \"{printerName}\".");

        try
        {
            var docInfo = new DOC_INFO_1 { pDocName = docName, pOutputFile = null, pDatatype = "RAW" };
            if (StartDocPrinterW(hPrinter, 1, ref docInfo) == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"Could not start a document on \"{printerName}\".");

            try
            {
                if (!StartPagePrinter(hPrinter))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), $"Could not start a page on \"{printerName}\".");
                try
                {
                    if (!WritePrinter(hPrinter, data, (uint)data.Length, out _))
                        throw new Win32Exception(Marshal.GetLastWin32Error(), $"Could not write to \"{printerName}\".");
                }
                finally
                {
                    EndPagePrinter(hPrinter);
                }
            }
            finally
            {
                EndDocPrinter(hPrinter);
            }
        }
        finally
        {
            ClosePrinter(hPrinter);
        }
    }
}