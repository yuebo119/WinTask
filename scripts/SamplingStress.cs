using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

int seconds = 10;
int cpuWorkers = Environment.ProcessorCount;
int ioThreads = 1;
string? probeExe = null;
string probeOutput = Path.Combine("local", "sampling", "stress-probe.txt");
string output = Path.Combine("local", "sampling", "stress-summary.txt");

for (int i = 0; i < args.Length; i++)
{
    string key = args[i];
    if (key == "--seconds" && i + 1 < args.Length)
    {
        seconds = int.Parse(args[++i], CultureInfo.InvariantCulture);
    }
    else if (key == "--cpu-workers" && i + 1 < args.Length)
    {
        cpuWorkers = int.Parse(args[++i], CultureInfo.InvariantCulture);
    }
    else if (key == "--io-threads" && i + 1 < args.Length)
    {
        ioThreads = int.Parse(args[++i], CultureInfo.InvariantCulture);
    }
    else if (key == "--probe" && i + 1 < args.Length)
    {
        probeExe = args[++i];
    }
    else if (key == "--probe-output" && i + 1 < args.Length)
    {
        probeOutput = args[++i];
    }
    else if (key == "--output" && i + 1 < args.Length)
    {
        output = args[++i];
    }
}

seconds = Math.Clamp(seconds, 1, 120);
cpuWorkers = Math.Clamp(cpuWorkers, 0, Math.Max(1, Environment.ProcessorCount * 2));
ioThreads = Math.Clamp(ioThreads, 0, 8);
probeExe ??= Path.Combine("src", "WinTask.Desktop", "bin", "Release", "net11.0-windows10.0.19041.0", "WinTask.exe");
if (!File.Exists(probeExe))
{
    Console.Error.WriteLine("Probe executable not found: " + probeExe);
    return 2;
}

Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(probeOutput))!);

var stop = new ManualResetEventSlim(false);
var cpuThreads = new Thread[cpuWorkers];
for (int i = 0; i < cpuThreads.Length; i++)
{
    var thread = new Thread(() =>
    {
        double accumulator = 1.0;
        long counter = 0;
        while (!stop.IsSet)
        {
            accumulator += Math.Sqrt((counter++ & 1023) + 1);
            if (accumulator > 1e12)
            {
                accumulator = 1.0;
            }
        }
    })
    {
        IsBackground = true,
        Name = "WinTask-Stress-Cpu-" + i.ToString(CultureInfo.InvariantCulture),
    };
    thread.Start();
    cpuThreads[i] = thread;
}

string ioPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output))!, "stress-io-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ".bin");
var ioWorkerThreads = new Thread[ioThreads];
for (int i = 0; i < ioWorkerThreads.Length; i++)
{
    var thread = new Thread(() =>
    {
        try
        {
            byte[] buffer = new byte[1024 * 1024];
            Random.Shared.NextBytes(buffer);
            using var stream = new FileStream(ioPath, FileMode.Create, FileAccess.Write, FileShare.Read, 1024 * 1024, FileOptions.WriteThrough);
            while (!stop.IsSet)
            {
                stream.Position = 0;
                stream.Write(buffer, 0, buffer.Length);
                stream.Flush(true);
            }
        }
        catch (IOException)
        {
            // Best-effort load generation; the probe result is the measured artifact.
        }
    })
    {
        IsBackground = true,
        Name = "WinTask-Stress-Io-" + i.ToString(CultureInfo.InvariantCulture),
    };
    thread.Start();
    ioWorkerThreads[i] = thread;
}

var probeStart = new ProcessStartInfo
{
    FileName = probeExe,
    UseShellExecute = false,
    RedirectStandardOutput = true,
    RedirectStandardError = true,
    CreateNoWindow = true,
};
probeStart.ArgumentList.Add("--sampling-probe");
probeStart.ArgumentList.Add(probeOutput);
probeStart.ArgumentList.Add("--sampling-probe-seconds");
probeStart.ArgumentList.Add(seconds.ToString(CultureInfo.InvariantCulture));

long startTicks = Stopwatch.GetTimestamp();
using Process? probe = Process.Start(probeStart);
int exitCode = -1;
if (probe is not null)
{
    probe.WaitForExit();
    exitCode = probe.ExitCode;
}

double elapsedSeconds = Stopwatch.GetElapsedTime(startTicks).TotalSeconds;
stop.Set();
for (int i = 0; i < cpuThreads.Length; i++)
{
    cpuThreads[i].Join(2000);
}

for (int i = 0; i < ioWorkerThreads.Length; i++)
{
    ioWorkerThreads[i].Join(2000);
}

try
{
    File.Delete(ioPath);
}
catch (IOException)
{
}

var inv = CultureInfo.InvariantCulture;
var summary = new StringBuilder(4096);
summary.Append(inv, $"timestampUtc={DateTimeOffset.UtcNow:O}\n");
summary.Append(inv, $"os={Environment.OSVersion.VersionString}\n");
summary.Append(inv, $"processorCount={Environment.ProcessorCount}\n");
summary.Append(inv, $"configuredCpuWorkers={cpuWorkers}\n");
summary.Append(inv, $"configuredIoThreads={ioThreads}\n");
summary.Append(inv, $"stressSeconds={seconds}\n");
summary.Append(inv, $"probeElapsedSeconds={elapsedSeconds:0.00}\n");
summary.Append(inv, $"probeExitCode={exitCode}\n");
summary.Append(inv, $"probeOutput={probeOutput}\n");
if (File.Exists(probeOutput))
{
    summary.Append(File.ReadAllText(probeOutput));
}
else
{
    summary.Append("probeOutputMissing=true\n");
}

string text = summary.ToString();
File.WriteAllText(output, text);
Console.Write(text);
return exitCode == 0 ? 0 : 1;
