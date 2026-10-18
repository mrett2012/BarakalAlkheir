param(
    [ValidateSet('Preview','Apply','Rollback')][string]$Mode='Preview',
    [Parameter(Mandatory=$true)][string]$ConfigPath,
    [Parameter(Mandatory=$true)][string]$SourceDatabase,
    [Parameter(Mandatory=$true)][string]$TargetDatabase,
    [Parameter(Mandatory=$true)][string]$PackagePath,
    [switch]$UseInstallmentAmount,
    [switch]$UseCalendarMonths,
    [switch]$NormalizeUnreceiptedStartMonths,
    [int]$RepairContractRentalId=0,
    [int]$CorrectPaymentId=0,
    [string]$CorrectForMonth,
    [int]$SequenceRentalId=0,
    [string]$SequenceFromMonth,
    [int[]]$SequenceFirstPaymentIds=@()
)
# The reference database is read-only evidence. Only the explicitly named target's
# legacy receipt links and explicitly reviewed amounts/billing months or installment dates may change.
# Explicit receipt sequencing can also mark only the exactly covered destination installments paid.
# No startup or schema migrations are run.
$ErrorActionPreference='Stop'
if($SourceDatabase -eq $TargetDatabase){throw 'Source and target must differ.'}
if($SequenceRentalId -lt 0){throw 'SequenceRentalId must be positive when supplied.'}
if(($SequenceRentalId -gt 0) -ne (-not [string]::IsNullOrWhiteSpace($SequenceFromMonth)) -or ($SequenceRentalId -gt 0) -ne ($SequenceFirstPaymentIds.Count -gt 0)){throw 'Supply SequenceRentalId, SequenceFromMonth (yyyy-MM), and the ordered SequenceFirstPaymentIds together.'}
if($SequenceRentalId -gt 0){
    if($UseCalendarMonths.IsPresent -or $UseInstallmentAmount.IsPresent -or $NormalizeUnreceiptedStartMonths.IsPresent -or $RepairContractRentalId -gt 0 -or $CorrectPaymentId -gt 0){throw 'Receipt sequencing must be previewed separately from other correction policies.'}
    $sequenceMonth=[DateTime]::ParseExact($SequenceFromMonth,'yyyy-MM',[Globalization.CultureInfo]::InvariantCulture)
}
if($RepairContractRentalId -lt 0){throw 'RepairContractRentalId must be positive when supplied.'}
if($RepairContractRentalId -gt 0 -and ($UseCalendarMonths.IsPresent -or $UseInstallmentAmount.IsPresent -or $CorrectPaymentId -gt 0)){throw 'Contract reconstruction must be previewed separately from other correction policies.'}
if($NormalizeUnreceiptedStartMonths.IsPresent -and -not $UseCalendarMonths.IsPresent){throw 'NormalizeUnreceiptedStartMonths requires UseCalendarMonths.'}
if($UseCalendarMonths.IsPresent -and $CorrectPaymentId -gt 0){throw 'Apply receipt date corrections separately before calendar normalization.'}
if(($CorrectPaymentId -gt 0) -ne (-not [string]::IsNullOrWhiteSpace($CorrectForMonth))){throw 'Supply both CorrectPaymentId and CorrectForMonth (yyyy-MM).'}
if($CorrectPaymentId -lt 0){throw 'CorrectPaymentId must be positive when supplied.'}
if($CorrectPaymentId -gt 0){$confirmedMonth=[DateTime]::ParseExact($CorrectForMonth,'yyyy-MM',[Globalization.CultureInfo]::InvariantCulture)}
. (Join-Path $PSScriptRoot 'Get-LicenceSqlConnectionString.ps1')
$builder=New-Object System.Data.SqlClient.SqlConnectionStringBuilder (Get-LicenceSqlConnectionString -ConfigPath $ConfigPath)
$builder.set_InitialCatalog($TargetDatabase)
$connectionString=$builder.ConnectionString
$packageFile=[IO.Path]::GetFullPath($PackagePath)
$outputDirectory=Split-Path -Parent $packageFile
if($Mode -eq 'Preview'){
    if(Test-Path -LiteralPath $packageFile){throw 'Package exists. Use a new path to preserve its original evidence.'}
    New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
}
$library=Join-Path $outputDirectory 'LegacyLicencePaymentReconciliation.dll'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
& $csc /nologo /target:library "/out:$library" /r:System.dll /r:System.Core.dll /r:System.Data.dll /r:System.Xml.dll (Join-Path $PSScriptRoot 'LegacyLicencePaymentReconciliation.cs')
if($LASTEXITCODE -ne 0){throw 'Reconciliation utility compilation failed.'}
[void][Reflection.Assembly]::LoadFrom($library)
if($Mode -eq 'Preview'){
    $package=[LegacyLicencePaymentReconciliation]::Preview($connectionString,$SourceDatabase,$UseInstallmentAmount.IsPresent)
    if($UseCalendarMonths.IsPresent){[LegacyLicencePaymentReconciliation]::EnableCalendarMonths($package,$NormalizeUnreceiptedStartMonths.IsPresent)}
    if($RepairContractRentalId -gt 0){[LegacyLicencePaymentReconciliation]::EnableContractMonthRepair($package,$RepairContractRentalId)}
    if($CorrectPaymentId -gt 0){[LegacyLicencePaymentReconciliation]::CorrectBillingMonth($package,$CorrectPaymentId,$confirmedMonth.Year,$confirmedMonth.Month)}
    if($SequenceRentalId -gt 0){[LegacyLicencePaymentReconciliation]::EnableReceiptSequenceRepair($package,$SequenceRentalId,$sequenceMonth,$SequenceFirstPaymentIds)}
    [LegacyLicencePaymentReconciliation]::SavePackage($package,$packageFile)
    $package.Tables['Plan'].Rows | Select-Object -Property $package.Tables['Plan'].Columns.ColumnName |
        Export-Csv -LiteralPath ($packageFile+'.links.csv') -NoClobber -NoTypeInformation -Encoding UTF8
    $dateCount=0
    if($package.Tables.Contains('DetailDatePlan')){
        $dateCount=$package.Tables['DetailDatePlan'].Rows.Count
        $package.Tables['DetailDatePlan'].Rows | Select-Object -Property $package.Tables['DetailDatePlan'].Columns.ColumnName |
            Export-Csv -LiteralPath ($packageFile+'.installment-dates.csv') -NoClobber -NoTypeInformation -Encoding UTF8
    }
    if($package.Tables.Contains('PaidFlagPlan')){
        $package.Tables['PaidFlagPlan'].Rows | Select-Object -Property $package.Tables['PaidFlagPlan'].Columns.ColumnName |
            Export-Csv -LiteralPath ($packageFile+'.paid-flags.csv') -NoClobber -NoTypeInformation -Encoding UTF8
        Write-Output ('Reviewed receipt sequence: '+$package.Tables['PaidFlagPlan'].Rows.Count+' exact destination installments will change from unpaid to paid; all other paid flags stay unchanged.')
    }
    Write-Output ('Preview: '+$package.Tables['Plan'].Rows.Count+' receipt corrections; '+$dateCount+' installment-date corrections; amount policy='+$package.Tables['Meta'].Rows[0].AmountPolicy+'; databases unchanged. Private package: '+$packageFile)
    return
}
$package=[LegacyLicencePaymentReconciliation]::LoadPackage($packageFile)
$meta=$package.Tables['Meta'].Rows[0]
if($UseInstallmentAmount.IsPresent -and (-not $package.Tables['Meta'].Columns.Contains('AmountPolicy') -or $meta.AmountPolicy -cne 'Installment')){throw 'Amount policy must be selected during preview and preserved in the reviewed package.'}
if($UseCalendarMonths.IsPresent -and (-not $package.Tables['Meta'].Columns.Contains('MonthPolicy') -or $meta.MonthPolicy -cne 'CalendarMonth')){throw 'Calendar-month policy must be selected during preview.'}
if($NormalizeUnreceiptedStartMonths.IsPresent -and (-not $package.Tables['Meta'].Columns.Contains('UnreceiptedMonthPolicy') -or $meta.UnreceiptedMonthPolicy -cne 'StartMonth')){throw 'Unreceipted month policy must match the reviewed package.'}
if($RepairContractRentalId -gt 0 -and (-not $package.Tables['Meta'].Columns.Contains('ContractRentalId') -or $meta.ContractRentalId -ne $RepairContractRentalId -or $meta.MonthPolicy -cne 'ContractOrdinal')){throw 'Contract rental and policy must match the reviewed package.'}
if($SequenceRentalId -gt 0 -and (-not $package.Tables['Meta'].Columns.Contains('SequenceRentalId') -or $meta.SequenceRentalId -ne $SequenceRentalId -or $meta.MonthPolicy -cne 'ReceiptSequence' -or $meta.SequenceFromMonth -ne $sequenceMonth -or $meta.SequenceFirstPaymentIds -cne ($SequenceFirstPaymentIds -join ','))){throw 'Sequence rental, first month, and ordered anchors must match the reviewed package.'}
if($CorrectPaymentId -gt 0){
    if(-not $package.Tables.Contains('BillingDateCorrections')){throw 'Billing month correction must be included during preview.'}
    $confirmedRows=@($package.Tables['BillingDateCorrections'].Rows | Where-Object {$_.PaymentId -eq $CorrectPaymentId -and $_.NewForDate.Year -eq $confirmedMonth.Year -and $_.NewForDate.Month -eq $confirmedMonth.Month})
    if($confirmedRows.Count -ne 1){throw 'Requested billing month correction does not match the reviewed package.'}
}
if($meta.SourceDatabase -cne $SourceDatabase -or $meta.TargetDatabase -cne $TargetDatabase){throw 'Package database names do not match this request.'}
if(@(Get-Process -Name BarakalAlkheir -ErrorAction SilentlyContinue).Count -ne 0){throw 'Close the local application before applying a data correction.'}
$connection=New-Object System.Data.SqlClient.SqlConnection($connectionString)
try {
    $connection.Open()
    $q=$connection.CreateCommand();$q.CommandTimeout=300
    try {
        $q.CommandText="SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE is_user_process=1 AND database_id=DB_ID() AND session_id<>@@SPID AND NOT (program_name LIKE 'Microsoft SQL Server Management Studio%' AND status='sleeping' AND open_transaction_count=0)"
        if([int]$q.ExecuteScalar() -ne 0){throw 'Other database clients are active. Close them before applying this package.'}
        $q.CommandText="SELECT CONVERT(nvarchar(260),SERVERPROPERTY('InstanceDefaultBackupPath'))"
        $backupDirectory=[string]$q.ExecuteScalar()
        if([string]::IsNullOrWhiteSpace($backupDirectory)){throw 'SQL Server backup directory unavailable.'}
        $backup=Join-Path $backupDirectory ($TargetDatabase+'_BeforeLegacyLinks_'+$Mode+'_'+[DateTime]::UtcNow.ToString('yyyyMMdd_HHmmss')+'_'+[guid]::NewGuid().ToString('N').Substring(0,8)+'.bak')
        [void]$q.Parameters.Add('@file',[Data.SqlDbType]::NVarChar,4000);$q.Parameters['@file'].Value=$backup
        $q.CommandText='BACKUP DATABASE ['+$TargetDatabase.Replace(']',']]')+'] TO DISK=@file WITH COPY_ONLY,CHECKSUM'
        [void]$q.ExecuteNonQuery()
        $q.CommandText='RESTORE VERIFYONLY FROM DISK=@file WITH CHECKSUM'
        [void]$q.ExecuteNonQuery()
        Write-Output ('Backup created and checksum-verified: '+$backup)
    } finally {$q.Dispose()}
} finally {$connection.Dispose()}
[LegacyLicencePaymentReconciliation]::Apply($connectionString,$SourceDatabase,$package,($Mode -eq 'Rollback'))
$dateCount=0
if($package.Tables.Contains('DetailDatePlan')){$dateCount=$package.Tables['DetailDatePlan'].Rows.Count}
if($package.Tables.Contains('PaidFlagPlan')){Write-Output ($Mode+' verified '+$package.Tables['PaidFlagPlan'].Rows.Count+' reviewed paid-flag changes; all other flags unchanged.')}
Write-Output ($Mode+' verified: '+$package.Tables['Plan'].Rows.Count+' receipt corrections; '+$dateCount+' installment-date corrections. Only reviewed fields changed. All other fields in all three target tables and all three reference tables are unchanged. Preserve the package for guarded rollback.')
