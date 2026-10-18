param([string]$OutputDirectory)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
if(-not $OutputDirectory){$OutputDirectory=Join-Path $root '.codex-build\legacy-payment-reconciliation-tests'}
$output=[IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($output) | Out-Null
$csc=Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
$exe=Join-Path $output 'LegacyLicencePaymentReconciliation.Tests.exe'
& $csc /nologo /target:exe /platform:x86 /main:LegacyLicencePaymentReconciliationTests "/out:$exe" /r:System.dll /r:System.Core.dll /r:System.Data.dll /r:System.Xml.dll /r:System.Xml.Linq.dll (Join-Path $root 'sql\LegacyLicencePaymentReconciliation.cs') (Join-Path $PSScriptRoot 'LegacyLicencePaymentReconciliation.Tests.cs')
if($LASTEXITCODE -ne 0){throw 'Legacy reconciliation test compilation failed.'}
& $exe (Join-Path $root 'BarakatAlkhreir\App.Config') (Join-Path $output 'packages')
if($LASTEXITCODE -ne 0){throw 'Legacy reconciliation verification failed.'}
