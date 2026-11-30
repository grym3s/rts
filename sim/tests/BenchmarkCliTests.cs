using System.Diagnostics;
using Xunit;

namespace Rts.Sim.Tests;

public class BenchmarkCliTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Short_workload_delivers_commands_once_without_false_arrivals(int ticks)
    {
        var report = await RunBench(20, ticks);

        Assert.Equal("0/20", report["arrived"]);
        Assert.Equal(ticks == 0 ? "0" : "20", report["commanded"]);
        if (ticks == 0)
        {
            Assert.Equal("0", report["moved"]);
            Assert.Equal("0.000", report["ms/avg"]);
        }
        else
        {
            Assert.InRange(int.Parse(report["moved"]), 1, 20);
        }
    }

    [Fact]
    public async Task Completed_single_unit_workload_reports_arrival_deterministically()
    {
        var first = await RunBench(1, 1000);
        var second = await RunBench(1, 1000);

        Assert.Equal("1", first["commanded"]);
        Assert.Equal("1", first["moved"]);
        Assert.Equal("1/1", first["arrived"]);
        Assert.Equal(first["hash"], second["hash"]);
        Assert.Equal(first["arrived"], second["arrived"]);
    }

    private static async Task<Dictionary<string, string>> RunBench(int units, int ticks)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "RTS.sln"))) root = root.Parent;
        Assert.NotNull(root);
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = root.FullName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(root.FullName, "tools", "bench", "bin", configuration, "net10.0", "Bench.dll"));
        start.ArgumentList.Add(units.ToString());
        start.ArgumentList.Add(ticks.ToString());
        start.Environment["LC_ALL"] = "C";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        var output = await stdout;
        var error = await stderr;
        Assert.True(process.ExitCode == 0, $"bench exit={process.ExitCode}\n{output}\n{error}");
        Assert.True(string.IsNullOrWhiteSpace(error), error);
        return output.Trim().Split(' ').Select(field => field.Split('=', 2))
            .ToDictionary(field => field[0], field => field[1]);
    }
}
