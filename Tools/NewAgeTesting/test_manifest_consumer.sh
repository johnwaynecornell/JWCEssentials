#!/usr/bin/env bash
# Run in a configured NewAge workspace after native and managed JWCEssentials builds.
set -euo pipefail
temp="$(mktemp -d)"
trap 'rm -rf -- "$temp"' EXIT
cd "$temp"
dotnet new console -n OfferingGuest -f net10.0 --no-restore
cd OfferingGuest
project=OfferingGuest.csproj
offerings=(MethodPack Mercury AnsiEffectSniffer)
newage_csproj show "${offerings[@]}" --recursive
newage_csproj apply "$project" "${offerings[@]}" --source --repo JWCEssentials --dry-run
newage_csproj apply "$project" "${offerings[@]}"
cp "$project" ../applied
newage_csproj apply "$project" "${offerings[@]}" --source --repo JWCEssentials
cmp ../applied "$project"
backups=(*.bak)
[[ -f "${backups[0]}" && ${#backups[@]} -eq 1 ]]

cat >Program.cs <<'CS'
using Mercury.net;
using JWCEssentials.net;

StandardContext context = new JWCFarm.FarmContext();
var grammar = new FluentCommandLine.FluentEnvironment();
grammar.EnsureRegistry(typeof(string));
CLIExpanderNs.CLIExpander.Process(["sample"], out var expanded);
if (!expanded.SequenceEqual(["sample"])) throw new Exception("Argument expansion failed");

string? color = null;
var sniffer = new JWCEssentials.AnsiEffectSniffer { Fg = (name, _) => color = name };
sniffer.Process("\u001b[31m"u8);
if (color != "red") throw new Exception("ANSI decoding failed");

UltraNumber.SetPrecisionAndAllocateStack(16, 1024 * 1024);
UltraNumber one = 1, three = 3;
double ratio = (double)(one / three);
if (!double.IsFinite(ratio) || Math.Abs(ratio - 1.0 / 3) > 1e-12) throw new Exception("Mercury division failed");
context.Output.WriteLine($"{expanded[0]} {color} {ratio}");
CS
dotnet run

# A regular app, without its own manifest, should identify Mercury by UltraNumber.
newage_csproj inspect bin/Debug/net10.0 --recursive
newage_csproj check --app bin/Debug/net10.0 --json > ../native-report.json
grep -F '"Mercury"' ../native-report.json >/dev/null
grep -F '"JWCEssentials.net"' ../native-report.json >/dev/null
