param(
    [Parameter(Mandatory)][string]$InkAssembly,
    [Parameter(Mandatory)][string]$StoryJson,
    [Parameter(Mandatory)][string]$Report,
    [ValidateRange(1, 10000)][int]$BranchesPerKnot = 32,
    [ValidateRange(1, 10000)][int]$StepsPerBranch = 128,
    [string[]]$SaveFiles = @(),
    [string[]]$CheckpointKnots = @(),
    [string]$BrainspaceTermsFile,
    [string]$LimitReport,
    [switch]$SavesOnly
)

$ErrorActionPreference = 'Stop'
[void][Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $InkAssembly).Path)
$json = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $StoryJson).Path)
$story = [Ink.Runtime.Story]::new($json)
$knots = @('') + @($story.mainContentContainer.namedContent.Keys | Where-Object { $_ -ne 'global decl' } | Sort-Object)
$seen = [Collections.Generic.HashSet[string]]::new()
$rows = [Collections.Generic.List[object]]::new()

function Add-Observation($knot, $kind, $path, $value, $tags) {
    if ([string]::IsNullOrWhiteSpace($value)) { return }
    $value = $value.Trim()
    $tagText = $tags -join ' | '
    if ($seen.Add("$knot`t$kind`t$path`t$value`t$tagText")) {
        $rows.Add([pscustomobject]@{ Knot = $knot; Kind = $kind; Path = $path; Text = $value; Tags = $tagText })
    }
}

$entries = @()
if (!$SavesOnly) {
    $entries += $knots | ForEach-Object { [pscustomobject]@{ Name = $_; State = $null } }
}
foreach ($file in $SaveFiles) {
    $save = Get-Content -LiteralPath $file -Raw -Encoding utf8 | ConvertFrom-Json
    if ($save.Story.value -isnot [string] -or !$save.Story.value) {
        throw "Missing Ink state in $file"
    }
    $entries += [pscustomobject]@{ Name = "save:$([IO.Path]::GetFileName($file))"; State = $save.Story.value }
}
foreach ($checkpoint in $CheckpointKnots) {
    if ($checkpoint -notin $knots) { throw "Unknown Ink checkpoint: $checkpoint" }
    $fresh = [Ink.Runtime.Story]::new($json)
    $fresh.allowExternalFunctionFallbacks = $true
    $fresh.ChoosePathString($checkpoint, $true, [object[]]@())
    $entries += [pscustomobject]@{ Name = "current:$checkpoint"; State = $fresh.state.ToJson() }
}
if ($BrainspaceTermsFile) {
    $terms = Import-Csv -LiteralPath $BrainspaceTermsFile -Delimiter ([char]9) |
        Select-Object -ExpandProperty English -Unique
    $saveEntries = @($entries | Where-Object { $null -ne $_.State })
    foreach ($saveEntry in $saveEntries) {
        foreach ($term in $terms) {
            $entries += [pscustomobject]@{ Name = "$($saveEntry.Name) [$term]"; State = $saveEntry.State; Brainspace = $term; Save = $saveEntry.Name }
        }
    }
}

if ($LimitReport) {
    $limited = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($row in (Import-Csv -LiteralPath $LimitReport -Delimiter ([char]9))) {
        if ($row.Kind -eq 'limit') { [void]$limited.Add($row.Knot) }
    }
    $entries = @($entries | Where-Object { $limited.Contains($_.Name) })
    if ($entries.Count -eq 0) { throw "No matching entry points in $LimitReport" }
}

$savedStory = $null
$savedStorySource = $null
foreach ($entry in $entries) {
    $knot = $entry.Name
    if ($entry.Brainspace -and $null -ne $savedStory -and $savedStorySource -eq $entry.Save) {
        $story = $savedStory
    } else {
        $story = [Ink.Runtime.Story]::new($json)
        if ($entry.Brainspace) {
            $savedStory = $story
            $savedStorySource = $entry.Save
        }
    }
    $story.allowExternalFunctionFallbacks = $true
    $queue = [Collections.Generic.Queue[object]]::new()
    $queue.Enqueue([pscustomobject]@{ State = $entry.State; Choice = -1 })
    $examined = 0
    while ($queue.Count -gt 0 -and $examined -lt $BranchesPerKnot) {
        $branch = $queue.Dequeue()
        $examined++
        try {
            if ($null -ne $branch.State) {
                $story.state.LoadJson($branch.State)
                if ($branch.Choice -ge 0) { $story.ChooseChoiceIndex($branch.Choice) }
                elseif ($entry.Brainspace) {
                    $variables = $story.variablesState
                    $variables.GetType().GetProperty('Item').SetValue(
                        $variables, [string]::Intern([string]$entry.Brainspace), [object[]]@('brainspace'))
                    Add-Observation $knot 'probe' '' ([string]$variables['brainspace']) @()
                    if (!$story.canContinue -and $story.currentChoices.Count -gt 0) {
                        $last = $story.currentChoices[$story.currentChoices.Count - 1]
                        if ($last.text -ceq 'repeat' -or ($last.tags.Count -gt 0 -and $last.tags[0] -ceq 'hide')) {
                            $story.ChooseChoiceIndex($last.index)
                            Add-Observation $knot 'probe' $last.pathStringOnChoice 'Entered saved Ink routing choice' @()
                        }
                    }
                }
            } elseif ($knot) {
                $story.ChoosePathString($knot, $true, [object[]]@())
            }
            $steps = 0
            while ($story.canContinue -and $steps -lt $StepsPerBranch) {
                $steps++
                $path = $story.state.currentPathString
                $line = $story.Continue()
                Add-Observation $knot 'line' $path $line $story.currentTags
                foreach ($variable in @('dualscreen', 'behindText', 'scrambledText', 'nimaThinkingText', 'glitchText')) {
                    $value = $story.variablesState[$variable]
                    if ($value -is [string] -and $value -notin @('KEEP_PREVIOUS', '!OFF')) {
                        Add-Observation $knot 'line' "$path [$variable]" $value @()
                    }
                }
            }
            if ($story.canContinue) {
                Add-Observation $knot 'limit' '' 'Continuation step limit reached' @()
                continue
            }
            if ($story.currentChoices.Count -gt 0) {
                $snapshot = $story.state.ToJson()
                foreach ($choice in $story.currentChoices) {
                    $kind = if ($choice.index -ge 4 -or $choice.text -ceq 'repeat' -or
                        ($choice.tags.Count -gt 0 -and $choice.tags[0] -ceq 'hide')) { 'hidden-choice' } else { 'choice' }
                    Add-Observation $knot $kind $choice.pathStringOnChoice $choice.text $choice.tags
                    if ($kind -eq 'hidden-choice') { continue }
                    if ($queue.Count + $examined -lt $BranchesPerKnot) {
                        $queue.Enqueue([pscustomobject]@{ State = $snapshot; Choice = $choice.index })
                    } else {
                        Add-Observation $knot 'limit' $choice.pathStringOnChoice 'Choice branch limit reached' $choice.tags
                    }
                }
            }
        } catch {
            Add-Observation $knot 'error' '' $_.Exception.GetBaseException().Message @()
        }
    }
}

$rows | Export-Csv -LiteralPath $Report -Delimiter "`t" -Encoding utf8 -NoTypeInformation
$rows | Group-Object Kind | Select-Object Name, Count
Write-Host "Entry points: $($entries.Count). Report: $Report"
