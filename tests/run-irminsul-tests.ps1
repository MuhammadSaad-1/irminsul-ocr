# Copyright (c) 2026 Muhammad Saad (Irminsul-Opt)
# Licensed under the Apache License, Version 2.0. See LICENSE in the project root.
[CmdletBinding()]
param(
    [string]$DependencyDirectory,
    [string]$CompilerPath
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
if (-not $DependencyDirectory) {
    $DependencyDirectory = Join-Path $repositoryRoot 'InventoryKamera\bin\x64\Debug'
}
$DependencyDirectory = (Resolve-Path -LiteralPath $DependencyDirectory).Path
if (-not $CompilerPath) {
    $visualStudioLocator = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $visualStudioLocator) {
        $CompilerPath = & $visualStudioLocator -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\Roslyn\csc.exe' | Select-Object -First 1
    }
    if (-not $CompilerPath) { $CompilerPath = (Get-Command csc.exe -ErrorAction Stop).Source }
}

$refDir = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
if (-not (Test-Path -LiteralPath (Join-Path $refDir 'mscorlib.dll'))) {
    $nugetRef = Join-Path $env:USERPROFILE '.nuget\packages\microsoft.netframework.referenceassemblies.net472\1.0.3\build\.NETFramework\v4.7.2'
    if (Test-Path -LiteralPath (Join-Path $nugetRef 'mscorlib.dll')) {
        $refDir = $nugetRef
    } else {
        throw 'Cannot locate .NET Framework 4.7.2 reference assemblies.'
    }
}

$exeRef = Join-Path $DependencyDirectory 'InventoryKamera.exe'
if (-not (Test-Path -LiteralPath $exeRef)) {
    throw "InventoryKamera.exe not found in $DependencyDirectory. Build the project first."
}

$testExe = Join-Path $DependencyDirectory 'IrminsulTests.exe'
& $CompilerPath /nologo /nostdlib /target:exe /platform:x64 /langversion:7.3 `
    "/out:$testExe" `
    "/reference:$(Join-Path $refDir 'mscorlib.dll')" `
    "/reference:$(Join-Path $refDir 'System.dll')" `
    "/reference:$(Join-Path $refDir 'System.Core.dll')" `
    "/reference:$(Join-Path $refDir 'System.Drawing.dll')" `
    "/reference:$exeRef" `
    (Join-Path $PSScriptRoot 'IrminsulTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'IrminsulTests compilation failed.' }

Copy-Item -LiteralPath (Join-Path $DependencyDirectory 'InventoryKamera.exe.config') -Destination ($testExe + '.config') -Force
& $testExe
if ($LASTEXITCODE -ne 0) { throw 'IrminsulTests failed.' }
