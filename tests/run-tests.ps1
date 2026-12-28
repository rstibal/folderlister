# End-to-end tests: builds real archives in a temporary folder and checks the reports.
# Run .\build.ps1 first.
$ErrorActionPreference = 'Stop'
$exe = Join-Path $PSScriptRoot '..\dist\FolderLister.exe'
$7z = Join-Path $PSScriptRoot '..\dist\7z.exe'
$work = Join-Path ([IO.Path]::GetTempPath()) ('FolderLister-test-' + [guid]::NewGuid().ToString('N'))
$data = Join-Path $work 'data'
$script:failed = 0

function Assert-That([string]$Name, [bool]$Ok) {
    if ($Ok) { Write-Host "  ok    $Name" } else { Write-Host "  FAIL  $Name" -ForegroundColor Red; $script:failed++ }
}
function Invoke-Lister([string]$Verb, [string]$Folder, [string]$Output) {
    $p = Start-Process $exe -ArgumentList $Verb, "`"$Folder\.`"", "`"$Output`"" -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "FolderLister $Verb exited with $($p.ExitCode)" }
}
function Invoke-7z { & $7z @args | Out-Null; if ($LASTEXITCODE -ne 0) { throw "7z failed: $args" } }

try {
    # --- Sample files. Non-ASCII names are built from codes so this script's encoding does not matter.
    $src = Join-Path $work 'src'
    New-Item -ItemType Directory -Force "$src\sub", "$data\deep\er", "$data\empty" | Out-Null
    $accent = 'caf' + [char]0xE9 + ' ' + [char]0x65E5 + '.txt'
    [IO.File]::WriteAllText("$src\hello.txt", 'hello')
    [IO.File]::WriteAllText("$src\sub\$accent", 'x')
    [IO.File]::WriteAllText("$src\=1+1.txt", 'formula')
    [IO.File]::WriteAllText("$data\plain, with comma.txt", 'just text')
    [IO.File]::WriteAllText("$data\PK notes.txt", 'PK is not enough to be a zip')

    Push-Location $src
    Invoke-7z a -tzip "$data\normal.zip" *
    Copy-Item "$data\normal.zip" "$data\deep\er\renamed.dat"
    Copy-Item "$data\normal.zip" "$data\no-extension"
    Copy-Item "$data\normal.zip" "$data\zip-called.rar"
    Invoke-7z a "$data\seven.7z" *
    Copy-Item "$data\seven.7z" "$data\seven.jpg"
    Invoke-7z a -ttar "$work\bundle.tar" *
    Copy-Item "$work\bundle.tar" "$data\bundle.tar"
    Invoke-7z a -tgzip "$data\bundle.tar.gz" "$work\bundle.tar"
    Copy-Item "$data\bundle.tar.gz" "$data\tgz-renamed.bin"
    Invoke-7z a -txz "$data\bundle.tar.xz" "$work\bundle.tar"
    Invoke-7z a -tbzip2 "$data\single.bz2" hello.txt
    Invoke-7z a -txz "$data\single.txt.xz" hello.txt
    Invoke-7z a -twim "$data\image.wim" *
    Invoke-7z a -psecret -mhe=on "$data\hidden-names.7z" *
    Invoke-7z a -tzip -psecret "$data\locked.zip" hello.txt
    & "$env:SystemRoot\System32\makecab.exe" hello.txt "$data\cabinet.cab" | Out-Null
    Pop-Location

    [IO.File]::WriteAllBytes("$data\empty.zip", [byte[]](@(0x50, 0x4B, 5, 6) + (@(0) * 18)))
    [IO.File]::WriteAllText("$data\broken.zip", 'this is not a zip')
    $bytes = [IO.File]::ReadAllBytes("$data\normal.zip")
    [IO.File]::WriteAllBytes("$data\cut-short.zip", $bytes[0..([int]($bytes.Length / 2))])

    # A path far over 260 characters
    $long = "$data\" + ((1..6 | ForEach-Object { 'n' * 50 }) -join '\')
    [IO.Directory]::CreateDirectory("\\?\$long") | Out-Null
    [IO.File]::Copy("$data\normal.zip", "\\?\$long\far.zip")

    # A link that loops back to the top
    New-Item -ItemType Junction -Path "$data\loop" -Target $data | Out-Null

    Write-Host 'Folder contents'
    Invoke-Lister list $data "$work\list.csv"
    $list = Import-Csv "$work\list.csv" -Encoding UTF8
    Assert-That 'lists a top-level file with its size' (($list | Where-Object Path -eq 'plain, with comma.txt').'Size (bytes)' -eq '9')
    Assert-That 'lists nested files' ([bool]($list | Where-Object Path -eq 'deep\er\renamed.dat'))
    Assert-That 'lists empty folders' (($list | Where-Object Path -eq 'empty').Type -eq 'Folder')
    Assert-That 'reaches very long paths' (@($list | Where-Object Name -eq 'far.zip').Count -eq 1)
    Assert-That 'lists but does not follow links' (@($list | Where-Object Path -like 'loop*').Count -eq 1)
    $expected = @(Get-ChildItem -LiteralPath $data -File).Count
    Assert-That 'top-level file count matches Windows' (@($list | Where-Object { $_.Type -eq 'File' -and $_.Path -notlike '*\*' }).Count -eq $expected)

    Invoke-Lister list $data "$work\list.txt"
    Assert-That 'writes a text version' ((Get-Content "$work\list.txt" -Raw -Encoding UTF8) -match 'deep\\er\\renamed\.dat')

    Write-Host 'Archive contents'
    Invoke-Lister archives $data "$work\arc.csv"
    $arc = Import-Csv "$work\arc.csv" -Encoding UTF8
    function Get-Rows([string]$Archive) { @($arc | Where-Object Archive -eq $Archive) }
    foreach ($a in 'normal.zip', 'deep\er\renamed.dat', 'no-extension', 'zip-called.rar', 'seven.7z', 'seven.jpg',
                   'bundle.tar', 'bundle.tar.gz', 'tgz-renamed.bin', 'bundle.tar.xz', 'image.wim') {
        $rows = Get-Rows $a
        Assert-That "$a lists every item" (($rows.'Item path' -contains 'hello.txt') -and ($rows.'Item path' -contains "sub\$accent") -and
            @($rows | Where-Object 'Item type' -eq 'File').Count -eq 3 -and @($rows | Where-Object Note).Count -eq 0)
    }
    Assert-That 'single compressed file is listed' (@(Get-Rows 'single.bz2').Count -eq 1)
    Assert-That 'nameless compressed file gets a name' ((Get-Rows 'single.txt.xz').'Item path' -eq 'single.txt')
    Assert-That 'cabinet is listed' ((Get-Rows 'cabinet.cab').'Item path' -contains 'hello.txt')
    Assert-That 'very long path archive is listed' (@($arc | Where-Object { $_.Archive -like '*far.zip' -and $_.'Item path' -eq 'hello.txt' }).Count -eq 1)
    Assert-That 'item size is reported' ((Get-Rows 'normal.zip' | Where-Object 'Item path' -eq 'hello.txt').'Size (bytes)' -eq '5')
    Assert-That 'locked zip still shows names' ((Get-Rows 'locked.zip').Encrypted -eq 'Yes')
    Assert-That 'hidden names are explained' ((Get-Rows 'hidden-names.7z').Note -like 'Password-protected*')
    Assert-That 'fake zip is explained' ((Get-Rows 'broken.zip').Note -like 'Could not be opened*')
    Assert-That 'cut-short zip is flagged' (@(Get-Rows 'cut-short.zip' | Where-Object Note).Count -eq 1)
    Assert-That 'empty zip is noted' ((Get-Rows 'empty.zip').Note -eq 'Empty archive')
    Assert-That 'ordinary files are ignored' (@($arc | Where-Object Archive -like '*.txt').Count -eq 0)
    Assert-That 'formula-like names are made safe' ((Get-Rows 'normal.zip').'Item path' -contains "'=1+1.txt")

    Invoke-Lister archives $data "$work\arc.txt"
    Assert-That 'writes a text version' ((Get-Content "$work\arc.txt" -Raw -Encoding UTF8) -match '=== seven\.jpg  \[7z\]')

    Invoke-Lister list $data "$data\inside.csv"
    Assert-That 'report saved in the folder leaves itself out' (@(Import-Csv "$data\inside.csv" | Where-Object Path -like 'inside.csv*').Count -eq 0)
}
finally {
    Set-Location $PSScriptRoot
    if (Test-Path "$data\loop") { [IO.Directory]::Delete("$data\loop") }  # the link only, not its target
    if (Test-Path $work) { [IO.Directory]::Delete("\\?\$work", $true) }
}

if ($script:failed) { Write-Host "$($script:failed) failed" -ForegroundColor Red; exit 1 }
Write-Host 'All passed'
