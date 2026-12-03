# DUTC Inventory build script
# Merges src\*.cs (in filename order) into DutcInventory_paste.cs for the
# Space Engineers Programmable Block. The config module (00_*) stays readable;
# all other modules are minified: comments and unneeded whitespace removed, local
# variables and parameters get short names. Fields, methods and types keep theirs.
# Run:  powershell -ExecutionPolicy Bypass -File build.ps1 [-Copy]
#   -Copy  also puts the result on the clipboard (build.bat does this)
param([switch]$Copy)

$ErrorActionPreference = 'Stop'
$limit = 100000
$outFile = Join-Path $PSScriptRoot "DutcInventory_paste.cs"

# one match per C# token; "skip" = comments and whitespace
$tokenRx = [regex]('(?s)(?<skip>//[^\n]*|/\*.*?\*/|\s+)' +
    '|@"(?:[^"]|"")*"|"(?:[^"\\\n]|\\.)*"|''(?:[^''\\\n]|\\.)+''' +
    '|(?<id>@?[A-Za-z_]\w*)|0[xX][\da-fA-F]+[uUlL]*|\d*\.?\d+(?:[eE][+-]?\d+)?[fFdDmMuUlL]*' +
    '|<<=|>>=|\+\+|--|&&|\|\||[=!<>+\-*/%&|^]=|<<|>>|\?\?|\?\.|::|->|=>|.')

# words that are never a local variable's name
$keywords = ('abstract as base bool break byte case catch char checked class const continue decimal default delegate do ' +
    'double else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface ' +
    'internal is lock long namespace new null object operator out override params private protected public readonly ' +
    'ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ' +
    'ulong unchecked unsafe ushort using virtual void volatile while add alias ascending async await by descending ' +
    'dynamic equals from get global group into join let nameof on orderby partial remove select set value var when ' +
    'where yield') -split ' '

function Stop-Build([string]$why) {
    Write-Host "FAIL: $why" -ForegroundColor Red
    exit 1
}

# old name -> short name for every local and parameter. One name means one new name across
# the whole script, and no new name is used anywhere else, so nothing can start pointing at
# something different: a name that should have been left alone is a compile error instead.
function Get-ShortNames($tokens, $configTokens) {
    $taken = New-Object 'Collections.Generic.HashSet[string]' (,[string[]]$keywords)
    $keep = New-Object 'Collections.Generic.HashSet[string]' (,[string[]]$keywords)
    foreach ($t in $configTokens) { if ($t.Groups['id'].Success) { [void]$taken.Add($t.Value); [void]$keep.Add($t.Value) } }

    # anything named directly in a class body is a member or a type: keep it
    $count = New-Object 'Collections.Generic.Dictionary[string,int]'
    $outer = New-Object Collections.Stack
    $inClass = $true; $classNext = $false; $paren = 0; $prev = ''
    foreach ($m in $tokens) {
        $t = $m.Value
        if ($t -ceq '{') { $outer.Push($inClass); $inClass = $classNext; $classNext = $false }
        elseif ($t -ceq '}') { $inClass = $outer.Pop() }
        elseif ($t -ceq '(' -or $t -ceq '[') { $paren++ }
        elseif ($t -ceq ')' -or $t -ceq ']') { $paren-- }
        elseif ($m.Groups['id'].Success) {
            [void]$taken.Add($t)
            if (@('class', 'struct', 'enum', 'interface') -ccontains $t) { $classNext = $true }
            if ($inClass -and $paren -eq 0) { [void]$keep.Add($t) }
            if ($t -cmatch '^[a-z]' -and $prev -cne '.' -and $prev -cne '?.') { $n = 0; [void]$count.TryGetValue($t, [ref]$n); $count[$t] = $n + 1 }
        }
        $prev = $t
    }

    # most used first, ties by name, in byte order: the same result on every machine
    $order = New-Object 'Collections.Generic.List[string]'
    foreach ($k in $count.Keys) { if (-not $keep.Contains($k)) { $order.Add(('{0:D6} {1}' -f (999999 - $count[$k]), $k)) } }
    $order.Sort([StringComparer]::Ordinal)
    $letters = [string[]][char[]]'abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ'
    $free = New-Object 'Collections.Generic.Queue[string]'
    foreach ($a in @('') + $letters) { foreach ($b in $letters) { if (-not $taken.Contains("$a$b")) { $free.Enqueue("$a$b") } } }

    $map = New-Object 'Collections.Generic.Dictionary[string,string]'
    foreach ($o in $order) {
        $name = $o.Substring(7)
        if ($free.Count -and $free.Peek().Length -lt $name.Length) { $map[$name] = $free.Dequeue() }
    }
    ,$map
}

function Get-Short($map, [string]$t, [string]$prev) {
    if ($prev -cne '.' -and $prev -cne '?.' -and $map.ContainsKey($t)) { $map[$t] } else { $t }
}

function Minify($all, $map) {
    $sb = New-Object System.Text.StringBuilder
    $gap = $false; $lineLen = 0; $prev = ''; $prevOld = ''
    foreach ($m in $all) {
        if ($m.Groups['skip'].Success) { $gap = $true; continue }
        $t = Get-Short $map $m.Value $prevOld
        if ($gap -and $prev) {
            # lines stay short enough for the in-game editor
            if ($lineLen -ge 200) { [void]$sb.Append("`n"); $lineLen = 0 }
            # a space only where the two tokens would read as something else without it
            elseif ("$($prev[-1])$($t[0])" -cmatch '^\w\w$' -or $tokenRx.Match("$prev$t").Value -cne $prev) { [void]$sb.Append(' '); $lineLen++ }
        }
        [void]$sb.Append($t); $lineLen += $t.Length; $prev = $t; $prevOld = $m.Value; $gap = $false
    }
    $sb.ToString()
}

function Get-Tokens([string]$code) { @($tokenRx.Matches($code) | Where-Object { -not $_.Groups['skip'].Success }) }

$files = @(Get-ChildItem (Join-Path $PSScriptRoot "src") -Filter *.cs | Sort-Object Name)
$config = ""
$source = ""
foreach ($f in $files) {
    $text = [IO.File]::ReadAllText($f.FullName) -replace "`r`n", "`n"
    if ($f.Name -like "00_*") { $config += $text } else { $source += "$text`n" }
}
if (-not $config -or -not $source) { Stop-Build "no config (00_*) or no code modules in src" }

$all = $tokenRx.Matches($source)
$tokens = Get-Tokens $source
$configTokens = Get-Tokens $config
foreach ($m in $tokens) {
    if ($m.Value -ceq '#') { Stop-Build "#if, #region and the like need their own line, the minifier can't keep them" }
    if ($m.Value -ceq '$') { Stop-Build 'a $"..." string hides variable names from the minifier, use + or string.Format' }
}
$open = 0; $close = 0
foreach ($m in $configTokens + $tokens) { if ($m.Value -ceq '{') { $open++ } elseif ($m.Value -ceq '}') { $close++ } }
if ($open -ne $close) { Stop-Build "unbalanced braces ($open open / $close close)" }

$map = Get-ShortNames $tokens $configTokens
$min = Minify $all $map

# read the result back: it must be the same tokens in the same order, only shorter names
$back = Get-Tokens $min
if ($back.Count -ne $tokens.Count) { Stop-Build "minifying changed the code ($($tokens.Count) tokens became $($back.Count))" }
$prev = ''
for ($i = 0; $i -lt $tokens.Count; $i++) {
    if ($back[$i].Value -cne (Get-Short $map $tokens[$i].Value $prev)) { Stop-Build "minifying changed '$($tokens[$i].Value)' into '$($back[$i].Value)'" }
    $prev = $tokens[$i].Value
}

$text = $config.TrimEnd() + "`n" + $min + "`n"
# every check comes before the write, so a bad build never replaces a good paste file
if ($text.Length -gt $limit) { Stop-Build "$($text.Length) chars - TOO BIG for the Programmable Block (limit $limit)" }
[IO.File]::WriteAllText($outFile, $text, (New-Object System.Text.UTF8Encoding($true)))

Write-Host "Characters : $($text.Length) / $limit (PB limit), $($map.Count) names shortened"
if ($text.Length -gt $limit - 5000) { Write-Host "WARNING: within $($limit - $text.Length) chars of the PB limit - time to trim." -ForegroundColor Yellow }
Write-Host "OK - paste DutcInventory_paste.cs into the Programmable Block." -ForegroundColor Green
if ($Copy) { Set-Clipboard -Value $text; Write-Host "Copied to clipboard." -ForegroundColor Green }
