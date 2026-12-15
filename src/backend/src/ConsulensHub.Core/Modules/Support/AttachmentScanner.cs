using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Support;

/// <summary>Antivirus check of an uploaded file before anyone can download it (D-094, SECURITY §11.4).</summary>
public interface IAttachmentScanner
{
    Task<AttachmentScanStatus> ScanAsync(string fullPath, CancellationToken ct);
}

/// <summary>
/// Microsoft Defender, already on the Windows server (no extra licence): <c>MpCmdRun -Scan -ScanType 3 -File … -DisableRemediation</c>.
/// Exit code 0 = no threat, 2 = threat found; anything else (missing Defender, timeout) = <see cref="AttachmentScanStatus.Failed"/>, so the
/// file stays blocked: a file is never downloadable without a successful check.
/// </summary>
public sealed class DefenderAttachmentScanner(IOptions<SupportOptions> options, ILogger<DefenderAttachmentScanner> logger) : IAttachmentScanner
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    public async Task<AttachmentScanStatus> ScanAsync(string fullPath, CancellationToken ct)
    {
        // Real-time protection may have removed the file as soon as it was written.
        if (!File.Exists(fullPath)) return AttachmentScanStatus.Infected;
        var exe = FindMpCmdRun(options.Value.MpCmdRunPath);
        if (exe is null)
        {
            logger.LogError("Microsoft Defender (MpCmdRun.exe) non trovato: l'allegato resta bloccato.");
            return AttachmentScanStatus.Failed;
        }

        var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "-Scan", "-ScanType", "3", "-File", fullPath, "-DisableRemediation" }) start.ArgumentList.Add(arg);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        try
        {
            using var process = Process.Start(start)!;
            _ = process.StandardOutput.ReadToEndAsync(timeout.Token);
            _ = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            if (!File.Exists(fullPath)) return AttachmentScanStatus.Infected;
            return process.ExitCode switch
            {
                0 => AttachmentScanStatus.Clean,
                2 => AttachmentScanStatus.Infected,
                var code => Failed(code),
            };
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(e, "Controllo antivirus non riuscito: l'allegato resta bloccato.");
            return AttachmentScanStatus.Failed;
        }

        AttachmentScanStatus Failed(int code)
        {
            logger.LogError("Microsoft Defender ha risposto con il codice {Code}: l'allegato resta bloccato.", code);
            return AttachmentScanStatus.Failed;
        }
    }

    private static string? FindMpCmdRun(string configured)
    {
        if (!string.IsNullOrWhiteSpace(configured)) return File.Exists(configured) ? configured : null;
        if (!OperatingSystem.IsWindows()) return null;
        var platform = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows Defender", "Platform");
        var newest = Directory.Exists(platform)
            ? Directory.GetDirectories(platform).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                .Select(d => Path.Combine(d, "MpCmdRun.exe")).FirstOrDefault(File.Exists)
            : null;
        var classic = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe");
        return newest ?? (File.Exists(classic) ? classic : null);
    }
}

/// <summary>No check: every file is accepted. Only for development on a machine without Defender (the API refuses it outside Development).</summary>
public sealed class NoAttachmentScanner : IAttachmentScanner
{
    public Task<AttachmentScanStatus> ScanAsync(string fullPath, CancellationToken ct) => Task.FromResult(AttachmentScanStatus.Clean);
}
