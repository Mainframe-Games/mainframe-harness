using System.Globalization;
using System.Text;
using MainframeHarness.Core.Claude;
using MainframeHarness.Core.Process;

namespace MainframeHarness.Ui;

internal sealed partial class HarnessUi
{
    private ClaudeUsage? _usage;
    private DateTime _usageTime;

    /// <summary>
    /// Claude's 5-hour and weekly limits in the top bar, from the same place the CLI's /usage reads them. Checked
    /// every five minutes; a failed read (no token yet, offline) keeps the last numbers rather than blanking them.
    /// </summary>
    private void TickUsage()
    {
        if ((DateTime.UtcNow - _usageTime).TotalMinutes < 5)
            return;
        _usageTime = DateTime.UtcNow;
        _ui.Run(() => ClaudeUsage.FetchAsync(ProcessRunner.Default), usage =>
        {
            if (usage is null)
                return;
            _usage = usage;
            RenderUsage();
        });
    }

    private void RenderUsage()
    {
        if (_usage is not { } usage)
            return;
        var sb = new StringBuilder();
        Window(sb, "5h", usage.FiveHour);
        Window(sb, "week", usage.SevenDay);
        SetRml("usage", sb.ToString());

        static void Window(StringBuilder sb, string label, UsageWindow? window)
        {
            if (window is not { } w)
                return;
            var colour = w.Percent >= 90 ? "c-red" : w.Percent >= 75 ? "c-amber" : "c-green";
            var resets = w.ResetsAt is { } at
                ? $" title=\"{label} limit resets {Markup.E(at.ToLocalTime().ToString("ddd d MMM, HH:mm", CultureInfo.InvariantCulture))}\""
                : "";
            sb.Append(CultureInfo.InvariantCulture, $"<div class=\"uwin\"{resets}><div class=\"dim\">{label}</div>")
              .Append(CultureInfo.InvariantCulture, $"<div class=\"ubar\"><div class=\"ufill {colour}\" style=\"width: {Math.Min(w.Percent, 100)}%;\"></div></div>")
              .Append(CultureInfo.InvariantCulture, $"<div class=\"upct\">{w.Percent}%</div></div>");
        }
    }
}
