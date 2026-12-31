// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Cosmos.TestRunner.Engine;

internal static class NativeBenchmarkReport
{
    private const string ReportPath = "benchmark-results.html";

    // HTML permits an implicit end of body. Each run appends one complete article.
    internal static void Append(string uart, string architecture, string framework)
    {
        Match match = Regex.Match(uart,
            @"\[NativeBench\] (\w+) iterations=(\d+) samples=(\d+) frequency_hz=(\d+) trampoline_ticks=(\d+) direct_ticks=(\d+)");
        if (!match.Success)
        {
            throw new InvalidDataException("Missing benchmark timing data in uart-output.log.");
        }

        string name = match.Groups[1].Value;
        long Number(int group) => long.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
        long iterations = Number(2);
        long samples = Number(3);
        long frequency = Number(4);
        long baseline = Number(5);
        long direct = Number(6);
        if (frequency <= 0 || baseline <= 0 || direct <= 0)
        {
            throw new InvalidDataException("Invalid benchmark timer values.");
        }

        double ratio = (double)baseline / direct;
        double change = (double)direct / baseline - 1;
        string summary = FormattableString.Invariant($"{ratio:F2}× · {change:+0.0%;-0.0%;0%} time");
        string Bar(string label, long ticks) => FormattableString.Invariant(
            $"""<div>{label}<i><span style="width:{100.0 * ticks / Math.Max(baseline, direct):F3}%"></span></i><b>{1000.0 * ticks / frequency:F2} ms</b></div>""");

        string entry = FormattableString.Invariant($"""
            <article>
            <section><h2>{name}</h2><strong class="{(change > 0 ? "slower" : "")}">{summary}</strong></section>
            <p>{WebUtility.HtmlEncode(architecture)} · {WebUtility.HtmlEncode(framework)} · {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC</p>
            {Bar("Trampoline", baseline)}
            {Bar("Direct", direct)}
            <footer>{samples} samples × {iterations:N0} iterations · {frequency:N0} Hz · {baseline:N0} vs {direct:N0} ticks</footer>
            </article>
            """);

        using var file = new StreamWriter(ReportPath, append: true);
        if (file.BaseStream.Length == 0)
        {
            using var header = new StreamReader(typeof(NativeBenchmarkReport).Assembly
                .GetManifestResourceStream("NativeBenchmarkHeader")!);
            file.WriteLine(header.ReadToEnd());
        }
        file.WriteLine(entry);
        Console.WriteLine($"\n  {name}  |  {architecture}  |  {framework}");
        Console.WriteLine($"  Trampoline {1000.0 * baseline / frequency,9:F2} ms");
        Console.WriteLine($"  Direct     {1000.0 * direct / frequency,9:F2} ms    {summary}");
        Console.WriteLine($"  Report     {Path.GetFullPath(ReportPath)}");
    }
}
