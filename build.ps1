param([string]$Version = '1.0.3')
$ErrorActionPreference = 'Stop'

if ($Version -notmatch '^\d+\.\d+\.\d+(\.\d+)?$') { throw "Versión no válida: $Version" }
$source = Join-Path $PSScriptRoot 'PygoraSyncAgent.cs'
$versionFile = Join-Path $env:TEMP ('PygoraBuildInfo-' + [guid]::NewGuid().ToString('N') + '.cs')
$dist = Join-Path $PSScriptRoot 'dist'
$output = Join-Path $dist 'PygoraSyncAgent.exe'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { throw 'No se encontró el compilador de .NET Framework de 64 bits.' }
New-Item -ItemType Directory -Path $dist -Force | Out-Null
"namespace PygoraTray { internal static class BuildInfo { internal const string Version = `"$Version`"; } }" | Set-Content -LiteralPath $versionFile -Encoding UTF8
try {
  $arguments = @(
    '/nologo', '/target:winexe', '/optimize+', "/out:$output",
    "/win32icon:$(Join-Path $PSScriptRoot 'pygora.ico')",
    "/win32manifest:$(Join-Path $PSScriptRoot 'PygoraSyncAgent.manifest')",
    '/reference:System.dll', '/reference:System.Net.Http.dll', '/reference:System.Web.Extensions.dll',
    '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll', '/reference:System.Core.dll',
    $source, $versionFile
  )
  & $csc @arguments
  if ($LASTEXITCODE -ne 0) { throw "La compilación terminó con código $LASTEXITCODE." }
  $hash = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash.ToLowerInvariant()
  "$hash *PygoraSyncAgent.exe" | Set-Content -LiteralPath (Join-Path $dist 'PygoraSyncAgent.exe.sha256') -Encoding ASCII
  Get-Item -LiteralPath $output | Select-Object FullName, Length
} finally {
  Remove-Item -LiteralPath $versionFile -Force -ErrorAction SilentlyContinue
}
