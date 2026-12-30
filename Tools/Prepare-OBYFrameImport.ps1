[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)]
    [string] $ProjectPath,

    [string] $BackupDirectory
)

$ErrorActionPreference = 'Stop'
$project = (Resolve-Path -LiteralPath $ProjectPath).ProviderPath
$manifestPath = Join-Path $project 'Packages/manifest.json'
$versionPath = Join-Path $project 'ProjectSettings/ProjectVersion.txt'
if (!(Test-Path -LiteralPath (Join-Path $project 'Assets') -PathType Container) -or
    !(Test-Path -LiteralPath $manifestPath -PathType Leaf) -or
    !(Test-Path -LiteralPath $versionPath -PathType Leaf)) {
    throw 'ProjectPath must point to an existing Unity project.'
}
if ((Get-Content -Raw -LiteralPath $versionPath) -notmatch '(?m)^m_EditorVersion:\s+6000\.') {
    throw 'This dependency list is for Unity 6 projects.'
}
$lockPath = Join-Path $project 'Temp/UnityLockfile'
if (Test-Path -LiteralPath $lockPath) {
    try {
        $lock = [IO.File]::Open($lockPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
        $lock.Dispose()
    }
    catch [IO.IOException] {
        throw 'Close this Unity project before preparing its package manifest.'
    }
}

# .unitypackage does not install UPM dependencies. These are needed on first script compilation.
$required = [ordered]@{
    'com.unity.nuget.newtonsoft-json' = '3.2.1'
    'com.unity.modules.audio' = '1.0.0'
    'com.unity.modules.androidjni' = '1.0.0'
    'com.unity.modules.imageconversion' = '1.0.0'
    'com.unity.modules.physics2d' = '1.0.0'
    'com.unity.modules.unitywebrequest' = '1.0.0'
    'com.unity.modules.unitywebrequesttexture' = '1.0.0'
}
$manifest = Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json
if ($manifest.dependencies -isnot [PSCustomObject]) {
    throw 'Packages/manifest.json must contain a dependencies object.'
}
$missing = @($required.Keys | Where-Object { $null -eq $manifest.dependencies.PSObject.Properties[$_] })
if ($missing.Count -eq 0) {
    Write-Output 'All OBYFrame dependencies are already declared.'
    return
}

if ($PSCmdlet.ShouldProcess($manifestPath, 'Add missing OBYFrame dependencies')) {
    if ([string]::IsNullOrWhiteSpace($BackupDirectory)) {
        $BackupDirectory = Join-Path $project 'OBYFrameImportBackup'
    }
    [void][IO.Directory]::CreateDirectory($BackupDirectory)
    $backup = Join-Path $BackupDirectory ('manifest-{0:N}.json' -f [guid]::NewGuid())
    Copy-Item -LiteralPath $manifestPath -Destination $backup
    foreach ($package in $missing) {
        $manifest.dependencies | Add-Member -NotePropertyName $package -NotePropertyValue $required[$package]
    }
    $temporary = Join-Path (Split-Path -Parent $manifestPath) ('manifest-{0:N}.tmp' -f [guid]::NewGuid())
    $replacementBackup = "$temporary.previous"
    try {
        $json = ConvertTo-Json -InputObject $manifest -Depth 64
        [IO.File]::WriteAllText($temporary, $json + [Environment]::NewLine, [Text.UTF8Encoding]::new($false))
        [IO.File]::Replace($temporary, $manifestPath, $replacementBackup)
    }
    finally {
        if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
        if ([IO.File]::Exists($replacementBackup)) { [IO.File]::Delete($replacementBackup) }
    }
    Write-Output ('Added: ' + ($missing -join ', '))
    Write-Output ('Backup: ' + $backup)
}
