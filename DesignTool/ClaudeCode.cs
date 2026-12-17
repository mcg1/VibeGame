using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace VibeGame.DesignTool;

/// <summary>Runs the locally installed Claude Code for one structured reply.</summary>
public static class ClaudeCode
{
    /// <summary>Reads the structured answer out of the result printed by <c>claude -p --output-format json</c>.</summary>
    public static string StructuredOutput(string output)
    {
        try
        {
            using var document = JsonDocument.Parse(output);
            var root = document.RootElement;
            if (root.TryGetProperty("is_error", out var failed) && failed.ValueKind == JsonValueKind.True)
                throw new InvalidDataException(root.TryGetProperty("result", out var reason) ? reason.ToString() : "Claude Code reported an error.");
            if (root.TryGetProperty("structured_output", out var shapes) && shapes.ValueKind == JsonValueKind.Object)
                return shapes.GetRawText();
            throw new InvalidDataException("Claude Code did not return a drawing. Try again.");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException("Claude Code's output could not be read.");
        }
    }

    // The native installer's location is checked too, as it is not always on PATH.
    private static string FindClaude() =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"))
            .Select(folder => Path.Combine(folder.Trim('"'), "claude.exe"))
            .FirstOrDefault(File.Exists)
        ?? throw new FileNotFoundException("Claude Code (claude.exe) was not found.");

    /// <summary>Runs Claude Code once, signed in with the user's Claude account.</summary>
    public static async Task<string> RunAsync(string description, string systemPrompt, string schema, CancellationToken cancel = default)
    {
        var start = new ProcessStartInfo(FindClaude())
        {
            // Away from the project, so none of its files or instructions are picked up.
            WorkingDirectory = Path.GetTempPath(),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var argument in new[]
        {
            "--print", "--output-format", "json", "--json-schema", schema, "--system-prompt", systemPrompt,
            // Drawing needs no tools, customisations or saved session.
            "--tools", "", "--safe-mode", "--no-session-persistence",
        })
            start.ArgumentList.Add(argument);
        // An API key would be billed separately instead of using the Claude plan.
        start.Environment.Remove("ANTHROPIC_API_KEY");
        start.Environment.Remove("ANTHROPIC_AUTH_TOKEN");

        using var process = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException("Claude Code did not start.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.StandardInput.WriteAsync(description.AsMemory(), timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            var printed = await output;
            if (printed.TrimStart().StartsWith('{')) return StructuredOutput(printed);
            var error = (await errors).Trim();
            throw new InvalidDataException(error.Length > 0 ? error : $"Claude Code exited with code {process.ExitCode}.");
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new TimeoutException("Claude Code took more than ten minutes.");
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }
}
