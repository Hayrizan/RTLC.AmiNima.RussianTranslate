param(
    [Parameter(Mandatory)][string]$GameDirectory,
    [Parameter(Mandatory)][string]$PluginDll,
    [Parameter(Mandatory)][string]$InkJson,
    [Parameter(Mandatory)][string]$FixtureJson
)

$ErrorActionPreference = 'Stop'
$managed = Join-Path $GameDirectory 'Am I Nima_Data\Managed'
$core = Join-Path $GameDirectory 'BepInEx\core'
Add-Type -TypeDefinition @"
using System;
using System.IO;
using System.Reflection;
public static class SaveQaAssemblyLoader {
    public static string[] Paths;
    public static Assembly Resolve(object sender, ResolveEventArgs args) {
        foreach (var dir in Paths) {
            var path = Path.Combine(dir, new AssemblyName(args.Name).Name + ".dll");
            if (File.Exists(path)) return Assembly.LoadFrom(path);
        }
        return null;
    }
    public static void Install(string[] paths) {
        Paths = paths;
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;
    }
}
public class SaveQaInkView {
    public object story;
    public string lastText;
    public bool on = true;
    public bool isOpen = true;
    public int removed;
    public void RemoveChildren() { removed++; }
}
"@
[SaveQaAssemblyLoader]::Install(@($managed, $core))
$ink = [Reflection.Assembly]::LoadFrom((Join-Path $managed 'Ink-Libraries.dll'))
$plugin = [Reflection.Assembly]::LoadFrom((Resolve-Path $PluginDll).Path)
$type = $plugin.GetType('RTLC.AmINima.RussianTranslation.ExplorationSavePatches', $true)
$flags = [Reflection.BindingFlags]'Static,Public,NonPublic'
$guard = $type.GetMethods($flags) | Where-Object { $_.Name -eq 'IsHiddenBedroomState' -and $_.GetParameters().Length -eq 3 }
$prefix = $type.GetMethod('RefreshViewPrefix', $flags)
$safe = $type.GetMethod('SafeRefreshPrefix', $flags)
$inkSource = [IO.File]::ReadAllText((Resolve-Path $InkJson).Path)
$fixtures = Get-Content -LiteralPath $FixtureJson -Raw -Encoding UTF8 | ConvertFrom-Json
foreach ($fixture in $fixtures) {
    $story = [Activator]::CreateInstance($ink.GetType('Ink.Runtime.Story'), [object[]]@($inkSource))
    $story.state.LoadJson($fixture.story)
    $choices = $story.currentChoices
    $count = $choices.Count
    $before = $story.state.ToJson()
    $actual = $guard.Invoke($null, [object[]]@($fixture.lastText, $story.canContinue, $choices))
    if ($actual -ne $fixture.expected) { throw "Unexpected guard for $($fixture.name): $actual" }
    $view = [SaveQaInkView]::new()
    $view.story = $story
    $view.lastText = $fixture.lastText
    $arguments = [object[]]@($view, $false, $false)
    $prefix.Invoke($null, $arguments)
    if ($arguments[2] -ne $fixture.expected -or $view.on -eq $fixture.expected) {
        throw "Load prefix state mismatch for $($fixture.name)"
    }
    $allowed = $safe.Invoke($null, [object[]]@($view))
    if ($allowed -eq $fixture.expected) { throw "safeRefresh guard mismatch for $($fixture.name)" }
    if ($fixture.expected -and ($view.on -or $view.isOpen -or $view.removed -ne 1)) {
        throw "Room controls were not restored for $($fixture.name)"
    }
    if ($story.state.ToJson() -cne $before -or $story.currentChoices.Count -ne $count) {
        throw "Ink state changed for $($fixture.name)"
    }
    if ($fixture.expected) {
        $story.ChooseChoiceIndex(2)
        $line = $story.Continue()
        if ($line -notmatch 'ugly things go on my feet') { throw "Unexpected room object line: $line" }
        Write-Host "$($fixture.name): blocked unsafe choice, $count hidden choices preserved; item 2 works: $line"
    } else {
        Write-Host "$($fixture.name): normal load unchanged ($count choices)"
    }
}
