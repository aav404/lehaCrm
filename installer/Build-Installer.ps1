[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string] $Version = '1.0.0',
    [string] $CompilerPath
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'PaymentRegistry/PaymentRegistry.csproj'
$output = Join-Path $root 'dist'

if (!$CompilerPath) {
    $CompilerPath = (Get-Command makensis.exe -ErrorAction SilentlyContinue).Source
    if (!$CompilerPath) {
        $CompilerPath = @(
            "${env:ProgramFiles(x86)}\NSIS\makensis.exe"
            "$env:ProgramFiles\NSIS\makensis.exe"
            "$env:LOCALAPPDATA\Programs\NSIS\makensis.exe"
        ) | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
    }
}
if (!$CompilerPath -or !(Test-Path -LiteralPath $CompilerPath -PathType Leaf)) {
    throw 'Install NSIS 3 or pass the path to makensis.exe using -CompilerPath.'
}

$tempRoot = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).ProviderPath
$staging = Join-Path $tempRoot ('LehaCrm-build-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $staging, $output -Force | Out-Null
try {
    $appFiles = Join-Path $staging 'app'
    dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:DebugType=None -p:AssemblyName=РеестрСчетов "-p:Version=$Version" -o $appFiles
    if ($LASTEXITCODE) { throw 'Application build failed.' }

    $cleanup = Join-Path $staging 'uninstall.nsh'
    $deletions = @(
        Get-ChildItem -LiteralPath $appFiles -File -Recurse | ForEach-Object {
            'Delete "$INSTDIR\{0}"' -f [IO.Path]::GetRelativePath($appFiles, $_.FullName)
        }
        Get-ChildItem -LiteralPath $appFiles -Directory -Recurse | Sort-Object { $_.FullName.Length } -Descending | ForEach-Object {
            'RMDir "$INSTDIR\{0}"' -f [IO.Path]::GetRelativePath($appFiles, $_.FullName)
        }
    )
    Set-Content -LiteralPath $cleanup -Encoding utf8BOM -Value $deletions

    $package = Join-Path $output "LehaCrm-Setup-x64-$Version.exe"
    & $CompilerPath /INPUTCHARSET UTF8 "/DAppVersion=$Version" "/DAppFiles=$appFiles" "/DAppCleanup=$cleanup" "/DAppOutput=$package" (Join-Path $PSScriptRoot 'LehaCrm.nsi')
    if ($LASTEXITCODE) { throw 'Installer compilation failed.' }

    Get-Item -LiteralPath $package
} finally {
    $directory = Get-Item -LiteralPath $staging
    if ($directory.Parent.FullName -eq $tempRoot -and !($directory.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $directory.FullName -Recurse -Force
    }
}
