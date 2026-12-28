# RimWorld over Steam Remote Play Together, for Windows. See README.md. Start it with remote-play.cmd.
# RimWorld doesn't have Remote Play Together, so it is started through the launch options of a game of yours that does.
#   remote-play.cmd            set up if needed, and start
#   remote-play.cmd --undo     put the other game's launch options back and remove what this made
#   remote-play.cmd --list     only show which of your games can be used
$Action = "$($args[0])"      # not param(): that doesn't take words that begin with two dashes
$ErrorActionPreference = "Stop"
trap { Write-Host "Error: $($_.Exception.Message)" -ForegroundColor Red; exit 1 }
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$HomeDir = if ($env:RWRP_HOME) { $env:RWRP_HOME } else { Join-Path $env:LOCALAPPDATA "rimworld-remote-play" }
$Next = Join-Path $HomeDir "start-rimworld"      # while this exists, the next start of the other game is RimWorld
$Launcher = Join-Path $HomeDir "launch.cmd"      # what Steam's launch options call
$RimWorld = "294100"
$Retro = "1306180"      # Retrocycles
$Mark = ".rimworld-remote-play"
$Utf8 = New-Object Text.UTF8Encoding($false)

function Stop-With($m) {
    if ($Action -eq "--start") { throw $m }   # shown in a window, further down
    Write-Host "Error: $m" -ForegroundColor Red; exit 1
}

function Find-Steam {
    if ($env:RWRP_STEAM) { return $env:RWRP_STEAM }
    $p = (Get-ItemProperty "HKCU:\Software\Valve\Steam" -ErrorAction SilentlyContinue).SteamPath
    if (-not $p -or -not (Test-Path (Join-Path $p "steamapps"))) { Stop-With "Steam wasn't found. Set RWRP_STEAM to its folder." }
    return [IO.Path]::GetFullPath($p)
}

function Get-Libraries($steam) {
    $all = @($steam)
    $vdf = Join-Path $steam "steamapps/libraryfolders.vdf"
    if (Test-Path $vdf) {
        foreach ($m in [regex]::Matches([IO.File]::ReadAllText($vdf), '"path"\s+"([^"]*)"')) { $all += $m.Groups[1].Value.Replace('\\', '\') }
    }
    $all | Where-Object { Test-Path (Join-Path $_ "steamapps") } | ForEach-Object { [IO.Path]::GetFullPath($_).TrimEnd('\', '/') } | Sort-Object -Unique
}

function Get-Field($file, $name) {
    $m = [regex]::Match([IO.File]::ReadAllText($file), '"' + $name + '"\s+"([^"]*)"')
    if ($m.Success) { $m.Groups[1].Value }
}

function Find-RimWorld($steam) {
    foreach ($l in Get-Libraries $steam) {
        $acf = Join-Path $l "steamapps/appmanifest_$RimWorld.acf"
        if (Test-Path $acf) {
            $game = Join-Path $l ("steamapps/common/" + (Get-Field $acf "installdir"))
            if (Test-Path $game) { return @{ Lib = $l; Game = [IO.Path]::GetFullPath($game) } }
        }
    }
    Stop-With "RimWorld isn't installed through Steam."
}

# Installed to the end, not only on its way.
function Test-Installed($steam, $id) {
    foreach ($l in Get-Libraries $steam) {
        $acf = Join-Path $l "steamapps/appmanifest_$id.acf"
        if ((Test-Path $acf) -and (Get-Field $acf "StateFlags") -eq "4") { return $true }
    }
    return $false
}

# Which installed games have Remote Play Together (category 44), asked of the Steam store.
function Get-Supported($steam) {
    $games = @{}
    foreach ($l in Get-Libraries $steam) {
        foreach ($f in Get-ChildItem (Join-Path $l "steamapps") -Filter "appmanifest_*.acf") {
            $id = Get-Field $f.FullName "appid"; $name = Get-Field $f.FullName "name"
            if ($id -and $id -ne $RimWorld -and $name -notmatch '^(Proton|Steam Linux Runtime|Steamworks Common)') { $games[$id] = $name }
        }
    }
    foreach ($id in $games.Keys | Sort-Object { $games[$_] }) {
        try { $r = Invoke-RestMethod "https://store.steampowered.com/api/appdetails?appids=$id&filters=categories" -TimeoutSec 15 }
        catch { Write-Host "  (the store didn't answer for $($games[$id]))"; continue }
        if ($r.$id.success -and ($r.$id.data.categories.id -contains 44)) { [pscustomobject]@{ Id = $id; Name = $games[$id] } }
    }
}

# The config of the account that was signed in last.
function Find-Config($steam) {
    $users = Join-Path $steam "config/loginusers.vdf"
    if (Test-Path $users) {
        foreach ($m in [regex]::Matches([IO.File]::ReadAllText($users), '"(7656\d+)"\s*\{([^}]*)\}')) {
            if ($m.Groups[2].Value -match '(?i)"mostrecent"\s+"1"') {
                $c = Join-Path $steam ("userdata/{0}/config/localconfig.vdf" -f ([int64]$m.Groups[1].Value - 76561197960265728))
                if (Test-Path $c) { return $c }
            }
        }
    }
    $newest = Get-ChildItem (Join-Path $steam "userdata/*/config/localconfig.vdf") -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $newest) { Stop-With "Steam's localconfig.vdf wasn't found. Sign in to Steam once." }
    return $newest.FullName
}

# The launch options of a game, escaped as in the file. Without $set they are returned, with it they are written.
function Edit-Options($file, $app, $value, [switch]$set) {
    $lines = [IO.File]::ReadAllText($file, $Utf8) -split "`n"
    $out = New-Object Collections.Generic.List[string]
    $stack = New-Object Collections.Generic.List[string]
    $apps = "/userlocalconfigstore/software/valve/steam/apps"; $want = "$apps/$app"
    $key = ""; $seen = $false; $done = $false
    foreach ($raw in $lines) {
        $cr = if ($raw.EndsWith("`r")) { "`r" } else { "" }
        $text = $raw.Trim()
        $path = "/" + ($stack -join "/")
        $option = "`t" * $stack.Count + "`"LaunchOptions`"`t`t`"$value`"" + $cr
        if ($text -eq "{") { $stack.Add($key.ToLower()); if (("/" + ($stack -join "/")) -eq $want) { $seen = $true } }
        elseif ($text -eq "}") {
            if ($set -and -not $done -and $path -eq $want) { $out.Add($option); $done = $true }
            if ($set -and -not $done -and -not $seen -and $path -eq $apps) {
                $t = "`t" * $stack.Count
                $out.Add("$t`"$app`"$cr"); $out.Add("$t{$cr"); $out.Add("$t`t`"LaunchOptions`"`t`t`"$value`"$cr"); $out.Add("$t}$cr"); $done = $true
            }
            if ($stack.Count) { $stack.RemoveAt($stack.Count - 1) }
        }
        elseif ($text -match '^"([^"]*)"$') { $key = $Matches[1] }
        elseif ($path -eq $want -and $text -match '^"LaunchOptions"\s+"(.*)"$') {
            if (-not $set) { return $Matches[1] }
            $out.Add($option); $done = $true; continue
        }
        $out.Add($raw)
    }
    if (-not $set) { return "" }
    if (-not $done) { Stop-With "couldn't change $file." }
    Copy-Item $file "$file.before-remote-play" -Force
    [IO.File]::WriteAllText($file, ($out -join "`n"), $Utf8)
}

# A game's Steam Input setting (Properties > Controller): "0" is off, "2" is on, "1" or nothing is Steam's default.
function Get-SteamInput($file, $app) {
    $stack = New-Object Collections.Generic.List[string]
    $want = "/userlocalconfigstore/apps/$app"; $key = ""
    foreach ($raw in [IO.File]::ReadAllText($file, $Utf8) -split "`n") {
        $text = $raw.Trim()
        if ($text -eq "{") { $stack.Add($key.ToLower()) }
        elseif ($text -eq "}") { if ($stack.Count) { $stack.RemoveAt($stack.Count - 1) } }
        elseif ($text -match '^"([^"]*)"$') { $key = $Matches[1] }
        elseif ($text -match '^"UseSteamControllerConfig"\s+"([^"]*)"$' -and ("/" + ($stack -join "/")) -eq $want) { return $Matches[1] }
    }
    return ""
}

# With Steam Input on, a controller does what its layout for the game says, and the one RimWorld comes with is for a
# keyboard and mouse. The mod needs a gamepad. So "Gamepad" is chosen for RimWorld, for each kind of controller that has
# nothing chosen yet. Steam reads these files when it starts, so they are only written while it is closed.
$Types = "xbox360", "xboxone", "ps3", "ps4", "ps5", "switch_pro", "generic"
$Choice = '(?m)^[ \t]*"' + $RimWorld + '"'

function Get-LayoutFile($steam, $config, $type) {
    $account = Split-Path (Split-Path (Split-Path $config)) -Leaf
    Join-Path $steam "steamapps/common/Steam Controller Configs/$account/config/configset_controller_$type.vdf"
}

function Test-MissingLayouts($steam, $config) {
    foreach ($t in $Types) {
        $f = Get-LayoutFile $steam $config $t
        if (-not (Test-Path $f) -or [IO.File]::ReadAllText($f, $Utf8) -notmatch $Choice) { return $true }
    }
    return $false
}

function Add-Layouts($steam, $config) {
    foreach ($t in $Types) {
        $f = Get-LayoutFile $steam $config $t
        New-Item -ItemType Directory -Path (Split-Path $f) -Force | Out-Null
        $text = if (Test-Path $f) { [IO.File]::ReadAllText($f, $Utf8) } else { "`"controller_config`"`n{`n}`n" }
        if ($text -match $Choice) { continue }
        $end = $text.LastIndexOf("}")     # the brace that closes the file
        if ($end -lt 0) { continue }
        $block = "`t`"$RimWorld`"`n`t{`n`t`t`"template`"`t`t`"controller_$($t)_gamepad_joystick.vdf`"`n`t}`n"
        [IO.File]::WriteAllText($f, $text.Insert($end, $block), $Utf8)
        Add-Content (Join-Path $HomeDir "layouts") $t
    }
}

# Takes out what Add-Layouts put in, unless the player has chosen something else since.
function Remove-Layouts($steam, $config) {
    $list = Join-Path $HomeDir "layouts"
    if (-not (Test-Path $list)) { return }
    foreach ($t in Get-Content $list) {
        $f = Get-LayoutFile $steam $config $t
        if (-not (Test-Path $f)) { continue }
        $ours = '(?m)^[ \t]*"' + $RimWorld + '"\s*\{\s*"template"\s+"controller_' + $t + '_gamepad_joystick\.vdf"\s*\}[ \t]*\r?\n'
        [IO.File]::WriteAllText($f, ([IO.File]::ReadAllText($f, $Utf8) -replace $ours, ""), $Utf8)
    }
}

function Test-SteamRunning { [bool](Get-Process steam -ErrorAction SilentlyContinue) }

function Close-Steam($steam) {
    if (-not (Test-SteamRunning)) { return }
    Write-Host "Steam has to be closed to change its settings. It is opened again right after."
    if ("$(Read-Host 'Save any game you have running. Close Steam now? [y/N]')" -notmatch '^(y|yes)$') { Stop-With "nothing was changed." }
    Start-Process (Join-Path $steam "steam.exe") "-shutdown"
    for ($i = 0; Test-SteamRunning; $i++) { if ($i -ge 90) { Stop-With "Steam didn't close. Close it and run this again." }; Start-Sleep 1 }
    Start-Sleep 2
    $script:Reopen = $true
}

# Removes the copy. Links are taken out by themselves, never followed: what they point to stays.
function Remove-Copy($dir) {
    foreach ($item in Get-ChildItem -LiteralPath $dir -Force) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            if ($item.PSIsContainer) { [IO.Directory]::Delete($item.FullName) } else { [IO.File]::Delete($item.FullName) }
        } elseif ($item.PSIsContainer) { Remove-Copy $item.FullName }
        else { [IO.File]::Delete($item.FullName) }
    }
    [IO.Directory]::Delete($dir)
}

function Add-DirLink($link, $target) { New-Item -ItemType Junction -Path $link -Target $target | Out-Null }

# Files are hard links and take no space; folders of data and mods are links.
function Copy-Tree($from, $to) {
    New-Item -ItemType Directory -Path $to -Force | Out-Null
    foreach ($item in Get-ChildItem -LiteralPath $from -Force) {
        $dest = Join-Path $to $item.Name
        if ($item.PSIsContainer) {
            if ($item.Name -eq "Mods") { New-Item -ItemType Directory -Path $dest | Out-Null }
            elseif ($item.Name -eq "Data") { Add-DirLink $dest $item.FullName }
            else { Copy-Tree $item.FullName $dest }
        } else {
            try { New-Item -ItemType HardLink -Path $dest -Target $item.FullName | Out-Null } catch { Copy-Item -LiteralPath $item.FullName $dest }
        }
    }
}

# Steam only hands Workshop mods to the game it started. So RimWorld is run from a copy that has them in its Mods folder.
function Start-RimWorld {
    $rw = Find-RimWorld (Find-Steam)
    $copy = Join-Path $rw.Lib "steamapps/common/RimWorld-RemotePlay"
    if (Test-Path $copy) {
        if (-not (Test-Path (Join-Path $copy $Mark))) { Stop-With "$copy exists and wasn't made by this. Move it away." }
        Remove-Copy $copy
    }
    New-Item -ItemType Directory -Path $copy | Out-Null
    New-Item -ItemType File -Path (Join-Path $copy $Mark) | Out-Null
    Copy-Tree $rw.Game $copy
    $mods = Join-Path $copy "Mods"
    if (-not (Test-Path $mods)) { Stop-With "RimWorld's Mods folder wasn't found." }
    foreach ($from in (Join-Path $rw.Game "Mods"), (Join-Path $rw.Lib "steamapps/workshop/content/$RimWorld")) {
        if (-not (Test-Path $from)) { continue }
        foreach ($m in Get-ChildItem -LiteralPath $from -Directory) {
            if (-not (Test-Path (Join-Path $mods $m.Name))) { Add-DirLink (Join-Path $mods $m.Name) $m.FullName }
        }
    }
    $exe = Get-ChildItem -LiteralPath $copy -Filter "RimWorld*.exe" | Select-Object -First 1
    if (-not $exe) { Stop-With "RimWorld's program wasn't found." }
    # The game drops mods that it can't find from the list, so keep the list from before.
    $list = Join-Path $env:USERPROFILE "AppData/LocalLow/Ludeon Studios/RimWorld by Ludeon Studios/Config/ModsConfig.xml"
    if (Test-Path $list) { Copy-Item $list (Join-Path $HomeDir "ModsConfig.backup.xml") -Force }
    # Steam takes the controller layout of the game it thinks is running. The other game's may turn a controller into a
    # keyboard, as Retrocycles' does, and then no button reaches the mod. So while RimWorld runs, Steam is told to treat
    # the controllers as it does for RimWorld itself. With Steam Input off for the other game, nothing is in the way.
    $other = Get-Content (Join-Path $HomeDir "chosen") -TotalCount 1 -ErrorAction SilentlyContinue
    $force = $other -and (Get-SteamInput (Find-Config (Find-Steam)) $other) -ne "0"
    if ($force) { Start-Process "steam://forceinputappid/$RimWorld" }
    try { Start-Process $exe.FullName -WorkingDirectory $copy -Wait }
    finally {
        # Back to normal. Steam only lets go after it was first given the desktop's layout (413080).
        if ($force) {
            Start-Process "steam://forceinputappid/413080"
            Start-Sleep 1
            Start-Process "steam://forceinputappid/0"
        }
    }
}

# ------------------------------------------------------------------ what was asked for

if ($Action -eq "--start") {
    # Steam started the other game through launch.cmd.
    try {
        if ((Test-Path $Next) -and ((Get-Date) - (Get-Item $Next).LastWriteTime).TotalMinutes -lt 10) { Remove-Item $Next; Start-RimWorld }
    } catch {
        # Steam started this, so there may be no window to read: show one.
        $log = Join-Path $HomeDir "last-run.log"
        $_ | Out-String | Set-Content $log
        Add-Type -AssemblyName System.Windows.Forms
        [void][Windows.Forms.MessageBox]::Show("RimWorld could not be started.`n`n$($_.Exception.Message)`n`nDetails are in $log", "RimWorld Remote Play")
        exit 1
    }
    exit 0
}

$steam = Find-Steam
if ($Action -eq "--list") {
    Write-Host "Asking the Steam store which of your games have Remote Play Together..."
    Get-Supported $steam | ForEach-Object { "$($_.Id)`t$($_.Name)" }
    exit 0
}

$config = Find-Config $steam
$chosen = Join-Path $HomeDir "chosen"
$app = ""; $name = ""; $original = ""
if (Test-Path $chosen) { $app, $name, $original = [IO.File]::ReadAllLines($chosen, $Utf8) }
$mine = $Launcher.Replace('\', '\\')
$isSet = $app -and (Edit-Options $config $app).Contains($mine)
$script:Reopen = $false

if ($Action -eq "--undo") {
    if ($isSet -or (Test-Path (Join-Path $HomeDir "layouts"))) { Close-Steam $steam }
    Remove-Layouts $steam $config
    if ($isSet) { Edit-Options $config $app $original -set; Write-Host "The launch options of $name are as before." }
    $copy = Join-Path (Find-RimWorld $steam).Lib "steamapps/common/RimWorld-RemotePlay"
    if (Test-Path (Join-Path $copy $Mark)) { Remove-Copy $copy }
    if (Test-Path $HomeDir) { Remove-Item -LiteralPath $HomeDir -Recurse -Force }
    if ($script:Reopen) { Start-Process (Join-Path $steam "steam.exe") }
    Write-Host "Removed."
    exit 0
}
if ($Action) { Stop-With "unknown option $Action. There are --undo and --list." }

Find-RimWorld $steam | Out-Null
New-Item -ItemType Directory -Path $HomeDir -Force | Out-Null
# A newer download replaces the installed copy.
if ($PSCommandPath -ne (Join-Path $HomeDir "remote-play.ps1")) { Copy-Item $PSCommandPath (Join-Path $HomeDir "remote-play.ps1") -Force }
# The other game's own command is run as it is unless this asked for RimWorld.
$cmd = @(
    '@echo off',
    'if exist "%~dp0start-rimworld" goto rimworld',
    '%*',
    'exit /b',
    ':rimworld',
    'powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0remote-play.ps1" --start'
) -join "`r`n"
[IO.File]::WriteAllText($Launcher, $cmd + "`r`n", [Text.Encoding]::Default)

if (-not $isSet) {
    Write-Host "RimWorld is started in place of another game, one with Remote Play Together."
    Write-Host "Retrocycles is best for this: it is free and small (about 40 MB), and your own games stay as they are."
    if ("$(Read-Host 'Use Retrocycles? [Y/n]')" -match '^(|y|yes)$') {
        $app = $Retro; $name = "Retrocycles"
        if (-not (Test-Installed $steam $Retro)) {
            Start-Process "steam://install/$Retro"
            Write-Host "Install Retrocycles in the window that Steam opens."
            while (-not (Test-Installed $steam $Retro)) {
                $a = Read-Host 'Press Enter here once it has finished (q to give up)'
                if ($null -eq $a -or $a -eq "q") { Stop-With "nothing was changed." }   # null: there is nothing to read
            }
        }
    } else {
        Write-Host "Asking the Steam store which of your games have Remote Play Together..."
        $games = @(Get-Supported $steam | Where-Object { $_.Id -ne $Retro })
        if (-not $games.Count) { Stop-With "none of your other installed games has Remote Play Together. Run this again and take Retrocycles." }
        Write-Host "The game still works as usual when you press Play on it."
        for ($i = 0; $i -lt $games.Count; $i++) { Write-Host ("  {0}) {1}" -f ($i + 1), $games[$i].Name) }
        $n = Read-Host "Which? [1]"; if (-not $n) { $n = "1" }
        if ($n -notmatch '^\d+$' -or [int]$n -lt 1 -or [int]$n -gt $games.Count) { Stop-With "there is no number $n." }
        $app = $games[[int]$n - 1].Id; $name = $games[[int]$n - 1].Name
    }
    Close-Steam $steam
    $original = Edit-Options $config $app
    $before = $original.Replace('\"', '"').Replace('\\', '\')
    $call = "`"$Launcher`" %command%"
    $options = if ($before.Contains("%command%")) { $before.Replace("%command%", $call) } elseif ($before) { "$call $before" } else { $call }
    [IO.File]::WriteAllLines($chosen, [string[]]@($app, $name, $original), $Utf8)
    Edit-Options $config $app ($options.Replace('\', '\\').Replace('"', '\"')) -set
}

if (Test-MissingLayouts $steam $config) {
    Write-Host "RimWorld is given Steam's Gamepad layout, for when Steam Input is on."
    Close-Steam $steam
    Add-Layouts $steam $config
}

New-Item -ItemType File -Path $Next -Force | Out-Null
(Get-Item $Next).LastWriteTime = Get-Date
if (-not (Test-SteamRunning)) { Start-Process (Join-Path $steam "steam.exe"); Write-Host "Waiting for Steam..."; Start-Sleep 15 }
Start-Process "steam://rungameid/$app"
Write-Host ""
Write-Host "RimWorld is starting in place of $name."
Write-Host "  1. Press Shift+Tab, pick a friend and choose Remote Play Together."
Write-Host "  2. Your friend presses Start on their controller to join."
