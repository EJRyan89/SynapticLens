using namespace System.Management.Automation.Language

# The hub guard's PowerShell reader. app/scripts/lib/hub-guard.mjs starts it to read one PowerShell command with
# PowerShell's own parser, and it prints what the guard needs in the order PowerShell would run it. It judges
# nothing: every decision is made in hub-guard.mjs, where the regression suite drives it.
#
# Input: the command as base64-encoded UTF-8 on stdin, so no console code page can alter it.
# Output: one JSON object — `{ error }` when PowerShell would refuse to parse the command (and so would run none
# of it), otherwise `{ events }`:
#   { kind: 'command', words: [{ text, dynamic }] }  one per command, its name first; `dynamic` means the text
#                                                    does not settle the value
#   { kind: 'gitEnv' }                               $env:GIT_DIR or $env:GIT_WORK_TREE was assigned
#   { kind: 'push' } ... { kind: 'pop' }             around a child pwsh's commands: its location dies with it
#   { kind: 'note', text }                           a nested command that could not be read
#
# Started with -Command rather than -File, so no execution policy applies to it.

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)

# The nesting followed through iex and pwsh -Command, matching the Bash reading's limit.
$maxDepth = 4

function New-Word([string] $text, [bool] $dynamic = $false) {
    @{ text = $text; dynamic = $dynamic }
}

# The value of a variable reference, when it is an environment variable the session has set.
function Get-EnvironmentValue([VariableExpressionAst] $variable) {
    if ($variable.VariablePath.DriveName -ne 'env') {
        return $null
    }
    [Environment]::GetEnvironmentVariable($variable.VariablePath.UserPath.Substring(4))
}

# One command element as the words it passes. `-Name:value` passes two.
function ConvertTo-Words([CommandElementAst] $element) {
    $words = [Collections.Generic.List[object]]::new()
    if ($element -is [CommandParameterAst]) {
        if ($null -eq $element.Argument) {
            $words.Add((New-Word $element.Extent.Text))
        } else {
            $words.Add((New-Word "-$($element.ParameterName)"))
            $words.AddRange([object[]] (ConvertTo-Words $element.Argument))
        }
    } elseif ($element -is [StringConstantExpressionAst]) {
        $words.Add((New-Word $element.Value))
    } elseif ($element -is [ConstantExpressionAst]) {
        $words.Add((New-Word "$($element.Value)"))
    } elseif ($element -is [VariableExpressionAst]) {
        $value = Get-EnvironmentValue $element
        $words.Add((New-Word "$value" ($null -eq $value)))
    } elseif ($element -is [ExpandableStringExpressionAst]) {
        # Expanded only when every expansion in it is an environment variable the session has set.
        $text = $element.Value
        $dynamic = $false
        foreach ($nested in $element.NestedExpressions) {
            $value = if ($nested -is [VariableExpressionAst]) { Get-EnvironmentValue $nested }
            if ($null -eq $value) {
                $dynamic = $true
                break
            }
            $text = $text.Replace($nested.Extent.Text, $value)
        }
        $words.Add((New-Word ($dynamic ? '' : $text) $dynamic))
    } else {
        $words.Add((New-Word '' $true))
    }
    , $words.ToArray()
}

# The lower-cased name a command is called by, without its directory, module or .exe.
function Get-CommandLeaf([CommandAst] $command) {
    $name = $command.GetCommandName()
    if ($null -eq $name) {
        return $null
    }
    [IO.Path]::GetFileNameWithoutExtension(($name -split '[\\/]')[-1]).ToLowerInvariant()
}

# The static script text after a pwsh or powershell -Command, which joins every word after it. $null when none
# is given, '' when what is given is not static.
function Get-ChildCommand([object[]] $words) {
    for ($index = 1; $index -lt $words.Count; $index++) {
        if (-not $words[$index].dynamic -and $words[$index].text -match '^-c(o(m(m(a(n(d)?)?)?)?)?)?$') {
            # Checked before slicing: a range whose end is below its start counts down rather than coming back empty.
            if ($index + 1 -ge $words.Count) {
                return ''
            }
            $rest = $words[($index + 1)..($words.Count - 1)]
            if ($rest | Where-Object { $_.dynamic }) {
                return ''
            }
            return ($rest | ForEach-Object { $_.text }) -join ' '
        }
    }
    $null
}

# Appends the events of `text`, read as PowerShell, to `events`. A nested command that does not parse runs none
# of itself but does not stop the command around it, so only the outermost parse error is reported as one.
function Read-Events([string] $text, [int] $depth, [Collections.Generic.List[object]] $events) {
    $tokens = $null
    $errors = $null
    $ast = [Parser]::ParseInput($text, [ref] $tokens, [ref] $errors)
    if ($errors.Count -gt 0) {
        if ($depth -eq 0) {
            throw [InvalidOperationException]::new($errors[0].Message)
        }
        $events.Add(@{ kind = 'note'; text = "a nested command does not parse ($($errors[0].Message))" })
        return
    }

    # Execution order is end order: a command's arguments, $( … ) included, run before it does.
    $nodes = $ast.FindAll({
            param($node)
            $node -is [CommandAst] -or $node -is [AssignmentStatementAst]
        }, $true) | Sort-Object { $_.Extent.EndOffset }

    foreach ($node in $nodes) {
        if ($node -is [AssignmentStatementAst]) {
            if ($node.Left -is [VariableExpressionAst] -and
                $node.Left.VariablePath.UserPath -match '^env:(GIT_DIR|GIT_WORK_TREE)$') {
                $events.Add(@{ kind = 'gitEnv' })
            }
            continue
        }

        $leaf = Get-CommandLeaf $node
        $words = [Collections.Generic.List[object]]::new()
        $elements = $node.CommandElements
        $words.Add(($null -eq $leaf ? (New-Word '' $true) : (New-Word $node.GetCommandName())))
        for ($index = 1; $index -lt $elements.Count; $index++) {
            $words.AddRange([object[]] (ConvertTo-Words $elements[$index]))
        }
        $events.Add(@{ kind = 'command'; words = $words.ToArray() })

        if ($leaf -eq 'iex' -or $leaf -eq 'invoke-expression') {
            $script = $words | Select-Object -Skip 1 | Where-Object { $_.dynamic -or -not $_.text.StartsWith('-') }
            if (@($script).Count -ne 1 -or $script.dynamic -or $depth + 1 -ge $maxDepth) {
                $events.Add(@{ kind = 'note'; text = "could not read the command passed to $leaf" })
            } else {
                Read-Events $script.text ($depth + 1) $events
            }
        } elseif ($leaf -eq 'pwsh' -or $leaf -eq 'powershell') {
            $child = Get-ChildCommand $words.ToArray()
            if ($null -eq $child) {
                continue
            }
            if ($child -eq '' -or $depth + 1 -ge $maxDepth) {
                $events.Add(@{ kind = 'note'; text = "could not read the command passed to $leaf" })
                continue
            }
            $events.Add(@{ kind = 'push' })
            Read-Events $child ($depth + 1) $events
            $events.Add(@{ kind = 'pop' })
        }
    }
}

$command = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([Console]::In.ReadToEnd().Trim()))
$events = [Collections.Generic.List[object]]::new()
try {
    Read-Events $command 0 $events
    @{ events = $events.ToArray() } | ConvertTo-Json -Depth 8 -Compress
} catch [InvalidOperationException] {
    @{ error = $_.Exception.Message } | ConvertTo-Json -Compress
}
