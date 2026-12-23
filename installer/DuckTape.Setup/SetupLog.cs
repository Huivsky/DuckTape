using System;
using System.IO;

namespace DuckTape.Setup;

public static class SetupLog
{
    private static readonly object Gate = new();
    private static readonly string LogPath = Path.Combine(Path.GetTempPath(), "DuckTape-Setup.log");

    public static string LogFilePath => LogPath;

    public static void Initialize()
    {
        try
        {
            lock (Gate)
            {
                File.WriteAllText(LogPath,
                    DateTime.Now.ToString("s") + " DuckTape Setup " +
                    (typeof(SetupLog).Assembly.GetName().Version?.ToString(3) ?? "0.7.0") + Environment.NewLine);
            }
        }
        catch
        {
            // Logging must never block installation.
        }
    }

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine);
            }
        }
        catch
        {
            // Logging must never block installation.
        }
    }
}
