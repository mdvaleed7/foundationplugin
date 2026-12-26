using System.Diagnostics;
using System.Text.Json;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.UIA3;

namespace OptiStruct.AutoVerify.GuiTests;

/// <summary>
/// G6: Real Windows Desktop WPF GUI Verification via FlaUI.UIA3 on FoundationDesigner.UI.exe.
/// Verifies real UIA Invoke outcomes (NOT merely that the window opens without crashing).
/// </summary>
[Trait("Gate", "G6")]
public sealed class MainWindowFlaUiTests
{
    private static string ResolveUiExe()
    {
        string? envPath = Environment.GetEnvironmentVariable("OPTISTRUCT_UI_EXE");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
            return envPath;

        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            string candidate = Path.Combine(dir, "FoundationDesigner.UI", "bin", "Release", "net8.0-windows", "FoundationDesigner.UI.exe");
            if (File.Exists(candidate)) return candidate;
            var parent = Directory.GetParent(dir);
            if (parent == null) break;
            dir = parent.FullName;
        }
        throw new FileNotFoundException("Could not locate FoundationDesigner.UI.exe. Build FoundationDesigner.UI in Release first.");
    }

    [Fact]
    public void RunFullCheckAndAutoSizeButtons_ProduceCorrectStatusTransitions()
    {
        string exe = ResolveUiExe();
        using var app = Application.Launch(new ProcessStartInfo(exe) { UseShellExecute = false });
        try
        {
            using var automation = new UIA3Automation();
            var window = app.GetMainWindow(automation, TimeSpan.FromSeconds(12));
            Assert.NotNull(window);

            var statusEl = Retry.WhileNull(
                () => window.FindFirstDescendant(cf => cf.ByAutomationId("TxtOverallStatus")),
                TimeSpan.FromSeconds(6)).Result;
            Assert.NotNull(statusEl);
            Assert.Contains("NOT CHECKED", statusEl.Name, StringComparison.OrdinalIgnoreCase);

            // Step 1: Confirm Gross SBC checkbox and invoke REAL BtnRunFullCheck -> must evaluate to PASS or FAIL (never remain NOT CHECKED!)
            var chkGross = window.FindFirstDescendant(cf => cf.ByAutomationId("ChkGrossSbcConfirmed"))?.AsCheckBox();
            Assert.NotNull(chkGross);
            chkGross.IsChecked = true;

            var btnRun = window.FindFirstDescendant(cf => cf.ByAutomationId("BtnRunFullCheck"))?.AsButton();
            Assert.NotNull(btnRun);
            var sw1 = Stopwatch.StartNew();
            btnRun.Invoke();

            var runOk = Retry.WhileFalse(
                () =>
                {
                    string s = window.FindFirstDescendant(cf => cf.ByAutomationId("TxtOverallStatus"))?.Name ?? "";
                    return s.Contains("PASS", StringComparison.OrdinalIgnoreCase)
                        || s.Contains("FAIL", StringComparison.OrdinalIgnoreCase);
                },
                TimeSpan.FromSeconds(5));
            sw1.Stop();
            string statusAfterRun = window.FindFirstDescendant(cf => cf.ByAutomationId("TxtOverallStatus"))?.Name ?? "";
            Assert.True(runOk.Result, $"Clicking BtnRunFullCheck after confirming Gross SBC must produce PASS or FAIL (actual: '{statusAfterRun}').");

            // Step 2: Uncheck Gross SBC and invoke BtnRunFullCheck -> must transition back to NOT CHECKED!
            chkGross.IsChecked = false;
            var sw2 = Stopwatch.StartNew();
            btnRun.Invoke();
            var revertOk = Retry.WhileFalse(
                () => (window.FindFirstDescendant(cf => cf.ByAutomationId("TxtOverallStatus"))?.Name ?? "").Contains("NOT CHECKED", StringComparison.OrdinalIgnoreCase),
                TimeSpan.FromSeconds(5));
            sw2.Stop();
            string statusAfterUncheck = window.FindFirstDescendant(cf => cf.ByAutomationId("TxtOverallStatus"))?.Name ?? "";
            Assert.True(revertOk.Result, $"Unchecking Gross SBC and clicking BtnRunFullCheck must return NOT CHECKED (actual: '{statusAfterUncheck}').");

            // Step 3: Re-confirm Gross SBC and invoke REAL BtnAutoSize -> must produce governing summary + PASS/FAIL!
            chkGross.IsChecked = true;
            var btnAuto = window.FindFirstDescendant(cf => cf.ByAutomationId("BtnAutoSize"))?.AsButton();
            Assert.NotNull(btnAuto);
            var sw3 = Stopwatch.StartNew();
            btnAuto.Invoke();
            var autoOk = Retry.WhileFalse(
                () =>
                {
                    string s = window.FindFirstDescendant(cf => cf.ByAutomationId("TxtOverallStatus"))?.Name ?? "";
                    string g = window.FindFirstDescendant(cf => cf.ByAutomationId("TxtGoverningSummary"))?.Name ?? "";
                    return (s.Contains("PASS", StringComparison.OrdinalIgnoreCase) || s.Contains("FAIL", StringComparison.OrdinalIgnoreCase))
                        && !string.IsNullOrWhiteSpace(g) && g != "—";
                },
                TimeSpan.FromSeconds(5));
            sw3.Stop();
            Assert.True(autoOk.Result, "Clicking BtnAutoSize must update TxtOverallStatus and TxtGoverningSummary.");

            double maxClickMs = Math.Round(Math.Max(sw1.Elapsed.TotalMilliseconds,
                Math.Max(sw2.Elapsed.TotalMilliseconds, sw3.Elapsed.TotalMilliseconds)), 2);
            Assert.True(maxClickMs < 4000.0, $"WPF click latency {maxClickMs} ms exceeded 4000 ms ceiling.");

            string? perfOut = Environment.GetEnvironmentVariable("OPTISTRUCT_GUI_PERF_OUT");
            if (!string.IsNullOrWhiteSpace(perfOut))
            {
                string? dir = Path.GetDirectoryName(perfOut);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var payload = new
                {
                    click1_run_check_ms = Math.Round(sw1.Elapsed.TotalMilliseconds, 2),
                    click2_uncheck_ms = Math.Round(sw2.Elapsed.TotalMilliseconds, 2),
                    click3_auto_size_ms = Math.Round(sw3.Elapsed.TotalMilliseconds, 2),
                    max_click_latency_ms = maxClickMs
                };
                File.WriteAllText(perfOut, JsonSerializer.Serialize(payload));
            }
        }
        finally
        {
            try { app.Close(); } catch (Exception ex) { Trace.WriteLine($"UI Close: {ex.Message}"); }
            try { if (!app.HasExited) app.Kill(); } catch (Exception ex) { Trace.WriteLine($"UI Kill: {ex.Message}"); }
        }
    }
}
