global using System.IO;
global using System.Diagnostics;
global using System.Text;
global using System.Text.Json;
global using System.Security.Cryptography;
global using System.Text.RegularExpressions;
global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Input;
global using System.Windows.Media;
global using Microsoft.Win32;
global using static Starter.UI;
global using static Starter.Paths;

namespace Starter;

static class Paths
{
    public static string Root = AppContext.BaseDirectory;
    public static string Full(string path) => Path.GetFullPath(Environment.ExpandEnvironmentVariables(path), Root);
    public static string Data => Full("Data");
    public static string Snapshots => Full(@"Data\Lists");
    public static string Standard => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"1C\1CEStart\ibases.v8i");
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public static T Clone<T>(T x) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(x))!;
    public static void Atomic(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var f = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                f.Write(Encoding.UTF8.GetBytes(text));
                f.Flush(true);
            }
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }
}
