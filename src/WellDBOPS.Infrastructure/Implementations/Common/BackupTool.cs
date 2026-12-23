using System.Diagnostics;
using System.Text;

namespace WellDBOPS.Infrastructure.Implementations;

internal static class BackupTool
{
    internal static string Host(string host) =>
        host is "localhost" or "127.0.0.1" or "::1" ? "host.docker.internal" : host;

    // 密码走标准输入，备份按二进制流写入，进程失败时不发布文件。
    internal static async Task DumpAsync(string image, string password, string[] command, string file)
    {
        var endpoint = OperatingSystem.IsWindows()
            ? "npipe:////./pipe/dockerDesktopLinuxEngine" : "unix:///var/run/docker.sock";
        var variable = image.StartsWith("mysql:") ? "MYSQL_PWD" : "PGPASSWORD";
        string[] args = ["--host", endpoint, "run", "--pull=never", "--rm", "-i", "--entrypoint", "sh",
            image, "-ec", $"IFS= read -r {variable}; export {variable}; exec \"$@\"", "sh", .. command];
        await using var output = File.Open(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await RunAsync("docker", args, output, password);
    }

    private static Process Start(string tool, string[] args)
    {
        var info = new ProcessStartInfo(tool)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return Process.Start(info) ?? throw new IOException($"无法启动 {tool}。");
    }

    internal static async Task RunAsync(string tool, string[] args, Stream? output = null, string? password = null)
    {
        using var process = Start(tool, args);
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            if (password != null)
                await process.StandardInput.BaseStream.WriteAsync(Encoding.UTF8.GetBytes(password + "\n"));
            process.StandardInput.Close();
            await process.StandardOutput.BaseStream.CopyToAsync(output ?? Stream.Null);
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) throw new IOException($"{tool} 执行失败。{await error}");
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }
}
