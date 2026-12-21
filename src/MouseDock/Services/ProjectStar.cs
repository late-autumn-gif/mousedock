using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace MouseDock.Services;

internal static class ProjectStar
{
    private const string Project = "late-autumn-gif/mousedock";
    internal const string Repository = "https://github.com/" + Project;
    internal enum Result { Starred, Opened, Failed }

    internal static async Task<Result> RunAsync(Func<Task<bool>> star, Func<bool> open)
    {
        try { if (await star()) return Result.Starred; }
        catch (Exception) { /* CLI 不可用时仍可在网页确认。 */ }
        try { return open() ? Result.Opened : Result.Failed; }
        catch (Exception) { return Result.Failed; }
    }

    internal static ProcessStartInfo Command()
    {
        // 只使用固定安装目录和用户登录的 CLI，不从工作目录、PATH 或 CI 令牌中查找凭据。
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GitHub CLI");
        var command = new ProcessStartInfo(Path.Combine(folder, "gh.exe"))
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList = { "api", "--hostname", "github.com", "--method", "PUT", "--silent", "user/starred/" + Project }
        };
        command.Environment.Remove("GH_TOKEN");
        command.Environment.Remove("GITHUB_TOKEN");
        command.Environment["GH_PROMPT_DISABLED"] = "1";
        command.Environment["GH_NO_UPDATE_NOTIFIER"] = "1";
        command.Environment["GH_NO_EXTENSION_UPDATE_NOTIFIER"] = "1";
        return command;
    }

    internal static async Task<bool> TryStarAsync()
    {
        var command = Command();
        if (!Path.IsPathFullyQualified(command.FileName) || !File.Exists(command.FileName)) return false;
        using var process = Process.Start(command);
        if (process == null) return false;
        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return process.ExitCode == 0;
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill();
            return false;
        }
    }

    internal static bool OpenRepository()
    {
        using var browser = Process.Start(new ProcessStartInfo(Repository) { UseShellExecute = true });
        return true;
    }
}
