using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Converge.Services
{
    // On Linux, .NET's TLS is OpenSSL, and distributions default it to security
    // level 2, which refuses the handshake of Windows 7 and Server 2008 R2 Remote
    // Desktop (SHA-1 signatures, a self-signed certificate): the server resets the
    // connection. Windows (SChannel) and macOS are not affected. So on Linux
    // Converge points OpenSSL at its own settings, at level 0, for every connection
    // it makes (Decisions.md: TLS on Linux). Found 2026-10-06: Win7 connected from
    // Windows but not from the Beelink.
    //
    // OpenSSL reads OPENSSL_CONF once, when it loads, so this runs before anything
    // touches cryptography. Environment.SetEnvironmentVariable is not enough: on
    // Linux it changes only .NET's own copy of the environment, not the one OpenSSL
    // reads, so the C library's setenv is called.
    public static class LinuxTls
    {
        public const string FileName = "converge-openssl.cnf";

        // The distribution's defaults with the security level lowered. Which TLS
        // versions are offered stays with Converge's own connect code.
        public const string Settings = """
            # Written by Converge at every start on Linux; edits are overwritten.
            # Security level 0 lets Windows 7 and Server 2008 R2 Remote Desktop connect.
            openssl_conf = openssl_init

            [openssl_init]
            ssl_conf = ssl_sect

            [ssl_sect]
            system_default = system_default_sect

            [system_default_sect]
            CipherString = DEFAULT:@SECLEVEL=0

            """;

        // Writes the settings into folder and points OpenSSL at them. Returns the
        // file used, or null when nothing was done: not Linux, or OPENSSL_CONF set
        // by the user, which wins.
        public static string? Prepare(string folder)
        {
            if (!OperatingSystem.IsLinux() || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OPENSSL_CONF")))
                return null;
            // The data folder, not /tmp: OpenSSL settings can load code, so the file
            // must not be one another user could put there first
            var path = Path.Combine(folder, FileName);
            Directory.CreateDirectory(folder);
            File.WriteAllText(path, Settings);
            if (setenv("OPENSSL_CONF", path, 1) != 0)
                throw new IOException($"Could not set OPENSSL_CONF (error {Marshal.GetLastPInvokeError()}).");
            return path;
        }

        [DllImport("libc", SetLastError = true)]
        private static extern int setenv(string name, string value, int overwrite);
    }
}
