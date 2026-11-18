using System.IO;
using VelarBrowser;
using Xunit;

namespace VelarBrowser.Tests;

public class CrashLogTests
{
    [Fact]
    public void Trim_keeps_only_the_recent_half()
    {
        var path = Path.Combine(Path.GetTempPath(), "velar-crash-" + Guid.NewGuid().ToString("N") + ".log");
        var line = new string('x', 99) + "\n";
        try
        {
            using (var writer = new StreamWriter(path))
            {
                for (var i = 0; i < 12000; i++) writer.Write(line);
            }
            Assert.True(new FileInfo(path).Length > 1024 * 1024);
            CrashLog.TrimToHalf(path, 1024 * 1024);
            Assert.Equal(1024 * 1024 / 2, new FileInfo(path).Length);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
