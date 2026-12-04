using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace MasterPOS.Licensing;

/// <summary>Stable, per-machine identifier. The license binds to this, so
/// copying license.dat to another machine fails its WrongMachine check.
///
/// Uses the Windows MachineGuid (HKLM\SOFTWARE\Microsoft\Cryptography —
/// generated once at OS install, survives reinstalls of the app) plus the
/// machine name, hashed to a lowercase hex string. The registry read is a
/// direct advapi32 P/Invoke so this project needs no extra NuGet package
/// and no machine-specific target framework; on non-Windows (or a locked
/// registry) it falls back to just the machine name.</summary>
public static class MachineFingerprint
{
    public static string Compute()
    {
        var machineGuid = ReadMachineGuid();
        var identity = string.IsNullOrEmpty(machineGuid)
            ? Environment.MachineName
            : $"{machineGuid}|{Environment.MachineName}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(identity));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string? ReadMachineGuid()
    {
        try
        {
const int KEY_READ = 0x20019;
            const uint HKLM = 0x80000002;
            const uint REG_SZ = 1;

            if (RegOpenKeyExW(new IntPtr((long)HKLM), @"SOFTWARE\Microsoft\Cryptography", 0, KEY_READ, out var key) != 0)
                return null;
            try
            {
                int size = 0;
                if (RegQueryValueExW(key, "MachineGuid", IntPtr.Zero, out var type, null, ref size) != 0 || size <= 1)
                    return null;
                var buffer = new byte[size];
                if (RegQueryValueExW(key, "MachineGuid", IntPtr.Zero, out type, buffer, ref size) != 0)
                    return null;
                if (type != REG_SZ)
                    return null;
                var text = Encoding.Unicode.GetString(buffer).TrimEnd('\0');
                return string.IsNullOrWhiteSpace(text) ? null : text;
            }
            finally
            {
                RegCloseKey(key);
            }
        }
        catch (Exception)
        {
            return null;
        }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int RegOpenKeyExW(IntPtr hKey, string lpSubKey, uint ulOptions, int samDesired, out IntPtr phkResult);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int RegQueryValueExW(IntPtr hKey, string lpValueName, IntPtr lpReserved, out uint lpType, byte[]? lpData, ref int lpcbData);

    [DllImport("advapi32.dll")]
    private static extern int RegCloseKey(IntPtr hKey);
}