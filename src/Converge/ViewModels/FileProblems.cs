using System;
using System.IO;

namespace Converge.ViewModels
{
    // Why a file or folder could not be used, in the user's words, for the dialogs
    // that report it. The exception itself goes to the log, not the user
    // (interface rules: errors are for logs, not users).
    public static class FileProblems
    {
        // Where the full error can be found, for the end of those dialogs
        public const string SeeLog = "The details are in the log (Help --> Open Log Folder).";

        // One sentence, or empty when the cause has no plainer name than the
        // message the log keeps
        public static string Cause(Exception ex) => ex switch
        {
            UnauthorizedAccessException => "Converge does not have permission to use it.",
            DirectoryNotFoundException or DriveNotFoundException => "The folder could not be found.",
            FileNotFoundException => "The file could not be found.",
            IOException io when IsDiskFull(io) => "The drive is full.",
            IOException => "The drive could not be used, or another program has the file open.",
            _ => string.Empty
        };

        // ERROR_DISK_FULL and ERROR_HANDLE_DISK_FULL on Windows; ENOSPC elsewhere
        private static bool IsDiskFull(IOException ex) =>
            OperatingSystem.IsWindows()
                ? (ex.HResult & 0xFFFF) is 112 or 39
                : ex.HResult == 28;
    }
}
