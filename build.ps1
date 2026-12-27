$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'plugin'
$output = Join-Path $PSScriptRoot 'dist/com.local.hwinfo.temperatures.sdPlugin'
New-Item -ItemType Directory -Force -Path $output | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$exe = Join-Path $output 'Temperatures.exe'
& $compiler /nologo /target:winexe /codepage:65001 /reference:System.Drawing.dll /reference:System.Web.Extensions.dll "/out:$exe" (Join-Path $source 'Temperatures.cs') (Join-Path $source 'Sensors.cs')
if ($LASTEXITCODE) { throw 'Compilation failed' }
$assets = 'manifest.json', 'ru.json', 'inspector.html', 'inspector.js', 'kaban.png'
foreach ($asset in $assets) {
    Copy-Item -LiteralPath (Join-Path $source $asset) -Destination $output -Force
}
$result = Start-Process -FilePath $exe -WorkingDirectory $output -ArgumentList '--icons' -WindowStyle Hidden -Wait -PassThru
if ($result.ExitCode) { throw 'Icon generation failed' }
$manifest = Get-Content -LiteralPath (Join-Path $source 'manifest.json') -Raw | ConvertFrom-Json
$icons = @($manifest.Icon, $manifest.CategoryIcon) + @($manifest.Actions.Icon)
$releaseFiles = @($assets + 'Temperatures.exe' + @($icons | Sort-Object -Unique | ForEach-Object { "$_.png" }))
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zipPath = Join-Path $PSScriptRoot 'dist/SysMonitor.zip'
$temporaryZip = "$zipPath.new"
$zipStream = [IO.File]::Open($temporaryZip, [IO.FileMode]::Create)
try {
    $archive = [IO.Compression.ZipArchive]::new($zipStream, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in $releaseFiles) {
            $entry = "com.local.hwinfo.temperatures.sdPlugin/$file"
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $output $file), $entry)
        }
    } finally { $archive.Dispose() }
} finally { $zipStream.Dispose() }
Move-Item -LiteralPath $temporaryZip -Destination $zipPath -Force
