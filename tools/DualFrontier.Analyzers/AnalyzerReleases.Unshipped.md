; Unshipped analyzer release — DualFrontier.Analyzers
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md
;
; Rules that enforce and wait for the next release roll. A rule moves to
; AnalyzerReleases.Shipped.md with that roll (ANALYZER_RULES section 3, release tracking).

### New Rules

Rule ID  | Category                    | Severity | Notes
---------|-----------------------------|----------|-------
DFK012_A | DualFrontier.Architecture   | Error    | К-L12 declared access — a system touches a component its [SystemAccess] does not declare. [Documentation](https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk012_a)
DFK012_B | DualFrontier.Architecture   | Warning  | К-L12 declared access — a [SystemAccess] entry the system never uses. [Documentation](https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk012_b)
DFK022   | DualFrontier.NativeBoundary | Error    | К-L22 entity identity — no fabricated EntityId Version. [Documentation](https://github.com/Crystalka228/Dual-Frontier/blob/main/docs/architecture/ANALYZER_RULES.md#dfk022)
