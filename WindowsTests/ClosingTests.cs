using System.Diagnostics;

namespace DailyFinds;

public class ClosingTests
{
    /// <summary>A browser that was opened from the app stays open after it, and must not keep the app's folder in use.</summary>
    [Fact]
    public void ProgramsOpenedFromTheAppLeaveItsFolderAlone()
    {
        string before = Directory.GetCurrentDirectory(), folder = Directory.CreateTempSubdirectory("DailyFindsTest").FullName;
        Process? opened = null;
        try
        {
            Directory.SetCurrentDirectory(folder);
            Program.LeaveFolder();
            opened = Process.Start(new ProcessStartInfo("cmd.exe", "/c pause") { CreateNoWindow = true, RedirectStandardInput = true })!;
            Directory.Delete(folder);
            Assert.False(opened.HasExited);
        }
        finally
        {
            Directory.SetCurrentDirectory(before);
            opened?.Kill();
            opened?.Dispose();
            if (Directory.Exists(folder)) Directory.Delete(folder);
        }
    }
}
