param(
    [Parameter(Mandatory)][string]$GameDirectory,
    [Parameter(Mandatory)][string]$PluginDirectory,
    [Parameter(Mandatory)][string]$Candidates,
    [Parameter(Mandatory)][string]$Report,
    [string]$WordAudit
)

# Run under Windows PowerShell (the plugin targets .NET Framework).
$ErrorActionPreference = 'Stop'
$managed = Join-Path $GameDirectory 'Am I Nima_Data\Managed'
$core = Join-Path $GameDirectory 'BepInEx\core'
Add-Type -TypeDefinition @"
using System;
using System.IO;
using System.Reflection;
public static class ResolverQaAssemblyLoader {
    public static string[] Paths;
    public static Assembly Resolve(object sender, ResolveEventArgs args) {
        var name = new AssemblyName(args.Name).Name;
        if (name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)) return null;
        foreach (var dir in Paths) {
            var path = Path.Combine(dir, name + ".dll");
            if (File.Exists(path)) return Assembly.LoadFrom(path);
        }
        return null;
    }
    public static void Install(string[] paths) {
        Paths = paths;
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;
    }
    public static void Uninstall() { AppDomain.CurrentDomain.AssemblyResolve -= Resolve; }
}
"@
[ResolverQaAssemblyLoader]::Install(@($managed, $core))
try {
    $plugin = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath (Join-Path $PluginDirectory 'RTLC.AmINima.RussianTranslation.dll')).Path)
    $flags = [Reflection.BindingFlags]'Static,Public,NonPublic'
    $prefix = 'RTLC.AmINima.RussianTranslation.'
    $store = $plugin.GetType($prefix + 'TranslationStore', $true)
    $tables = $plugin.GetType($prefix + 'FullGameTables', $true)
    $pluginType = $plugin.GetType($prefix + 'Plugin', $true)
    [void][Reflection.Assembly]::LoadFrom((Join-Path $core 'BepInEx.dll'))
    $pluginType.GetProperty('Log', $flags).SetValue($null, [BepInEx.Logging.ManualLogSource]::new('Resolver QA'))
    $tables.GetField('_directory', $flags).SetValue($null, (Join-Path (Resolve-Path $PluginDirectory).Path 'Tables'))
    $tables.GetMethod('ReadTables', $flags).Invoke($null, @())
    $tables.GetProperty('IsAvailable', $flags).SetValue($null, $true)
    $load = $store.GetMethod('LoadLines', $flags)
    foreach ($file in (Get-ChildItem (Join-Path $PluginDirectory 'Text') -Filter '*.txt' | Sort-Object Name)) {
        $load.Invoke($null, [object[]]@([IO.File]::ReadAllLines($file.FullName), $file.FullName))
    }
    $choice = $store.GetMethod('TranslateChoiceString', $flags)
    $general = $store.GetMethod('TryTranslate', $flags)
    $letter = $plugin.GetType($prefix + 'SafeLockPatches', $true).GetMethod('TranslateLockLetter', $flags)
    foreach ($password in @(@{ En = 'POND'; Ru = 'ПОНД' }, @{ En = 'NIMA'; Ru = 'НИМА' })) {
        $actual = -join @(foreach ($ch in $password.En.ToCharArray()) { $letter.Invoke($null, [object[]]@([char]$ch)) })
        if ($actual -cne $password.Ru) {
            throw "Lock regression: '$($password.En)' -> '$actual'; expected '$($password.Ru)'"
        }
    }
    $cases = @(
        @{ Text = 'repeat'; Expected = $null },
        @{ Text = 'KEEP_PREVIOUS'; Expected = $null },
        @{ Text = '!OFF'; Expected = $null },
        @{ Text = "YOU: I don’t know."; Expected = 'Я не знаю.' },
        @{ Text = 'Animal instincts.'; Expected = 'Животные инстинкты.' },
        @{ Text = 'Nima amiN'; Expected = 'Нима амиН' }
    )
    foreach ($case in $cases) {
        $actual = $choice.Invoke($null, [object[]]@($case.Text))
        if ($actual -cne $case.Expected) {
            throw "Choice regression: '$($case.Text)' -> '$actual'; expected '$($case.Expected)'"
        }
    }
    foreach ($inputText in @('<b>[Fear]</b> Apologize.', '<b>[Страх]</b> Apologize.', '<b>[Fear]</b> Извиниться.')) {
        $arguments = [object[]]@($inputText, $null, $null)
        if (!$general.Invoke($null, $arguments) -or $arguments[1] -cne '<b>[Страх]</b> Извиниться.') {
            throw "History regression: '$inputText' -> '$($arguments[1])'"
        }
    }
    if ($WordAudit) {
        $wordCount = 0
        foreach ($word in (Import-Csv -LiteralPath $WordAudit -Delimiter "`t" -Encoding UTF8)) {
            $actual = $choice.Invoke($null, [object[]]@($word.English))
            if ($actual -cne $word.Russian) {
                throw "Fusion choice: '$($word.English)' -> '$actual'; expected '$($word.Russian)'"
            }
            $argsForDisplay = [object[]]@($word.English, $null, $null)
            if (!$general.Invoke($null, $argsForDisplay) -or $argsForDisplay[1] -cne $word.Russian) {
                throw "Fusion display: '$($word.English)' -> '$($argsForDisplay[1])'; expected '$($word.Russian)'"
            }
            $wordCount++
        }
        Write-Host "Fusion graph resolver: $wordCount exact labels verified in choice and display paths."
    }
    $missing = [Collections.Generic.List[object]]::new()
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $matched = 0
    foreach ($row in (Import-Csv -LiteralPath $Candidates -Delimiter "`t")) {
        if ($row.Kind -ne 'choice') { continue }
        $source = $row.Text.Trim()
        if ($source -in @('repeat', 'KEEP_PREVIOUS', '!OFF') -or $source -notmatch '[a-z]' -or !$seen.Add($source)) { continue }
        $actual = $choice.Invoke($null, [object[]]@($source))
        if (!$actual -or $actual -notmatch '[А-Яа-яЁё]') {
            $missing.Add($row)
        } else {
            $matched++
        }
    }
    $missing | Export-Csv -LiteralPath $Report -Delimiter "`t" -NoTypeInformation -Encoding UTF8
    Write-Host "Choice resolver: $matched matched, $($missing.Count) unmatched; 9 choice/history and 2 lock regression cases passed."
    if ($missing.Count) { exit 1 }
}
finally {
    [ResolverQaAssemblyLoader]::Uninstall()
}
