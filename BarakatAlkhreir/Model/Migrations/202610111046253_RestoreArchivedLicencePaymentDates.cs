namespace BarakalAlkheir.Model.Migrations
{
    using System;
    using System.Data.Entity.Migrations;
    
    public partial class RestoreArchivedLicencePaymentDates : DbMigration
    {
        public override void Up()
        {
            // A legacy detail ID can belong to another rental or month. Recover dates only
            // from an independently unique rental/month/amount match; preserve financial state.
            // The original receipt table was retained by the preceding migration as this archive.
            Sql(@"DECLARE @lockResult int;
EXEC @lockResult=sys.sp_getapplock @Resource=N'BarakalAlkheir.LicenceRentals',
    @LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=10000;
IF @lockResult<0 BEGIN RAISERROR('Cannot lock licence rentals for payment date recovery.',16,1); RETURN; END;
IF OBJECT_ID('dbo.RentLicensesPaymentArchive_20261011','U') IS NULL
BEGIN RAISERROR('The original receipt archive is required for payment date recovery.',16,1); RETURN; END;
IF EXISTS(SELECT 1 FROM sys.triggers WHERE parent_id=OBJECT_ID('dbo.RentLicensesDetails') AND is_disabled=0)
BEGIN RAISERROR('Review installment triggers before recovering payment dates.',16,1); RETURN; END;
DECLARE @lockedCount bigint, @archiveCreated datetime;
SELECT @lockedCount=COUNT_BIG(*) FROM dbo.RentLicenses WITH (TABLOCKX,HOLDLOCK);
SELECT @lockedCount=COUNT_BIG(*) FROM dbo.RentLicensesDetails WITH (TABLOCKX,HOLDLOCK);
SELECT @lockedCount=COUNT_BIG(*) FROM dbo.RentLicensesPaymentArchive_20261011 WITH (TABLOCKX,HOLDLOCK);
SELECT @archiveCreated=create_date FROM sys.objects WHERE object_id=OBJECT_ID('dbo.RentLicensesPaymentArchive_20261011');
SELECT * INTO #OriginalLicenceDateRecovery FROM dbo.RentLicensesDetails;

-- Count all rows before filtering: different amounts, unpaid installments, and already
-- allocated receipts still make a rental/month ambiguous.
;WITH Receipts AS (
 SELECT p.*,DATEDIFF(month,0,p.rentLicPay_ForDate) AS BillingMonth,
 COUNT_BIG(*) OVER(PARTITION BY p.rentLicenseID,DATEDIFF(month,0,p.rentLicPay_ForDate)) AS ReceiptCount
 FROM dbo.RentLicensesPaymentArchive_20261011 p),
Installments AS (
 SELECT d.*,DATEDIFF(month,0,DATEADD(month,CASE WHEN DAY(d.rd_fromDate)>10 THEN 1 ELSE 0 END,d.rd_fromDate)) AS BillingMonth,
 COUNT_BIG(*) OVER(PARTITION BY d.rentLicenseID,DATEDIFF(month,0,
 DATEADD(month,CASE WHEN DAY(d.rd_fromDate)>10 THEN 1 ELSE 0 END,d.rd_fromDate))) AS InstallmentCount
 FROM dbo.RentLicensesDetails d)
SELECT d.rentLicencesDetailsID,p.rentLicPay_PaymentDate AS PaymentDate
INTO #RecoveredLicencePaymentDates
FROM Installments d JOIN Receipts p ON p.rentLicenseID=d.rentLicenseID AND p.BillingMonth=d.BillingMonth
WHERE d.InstallmentCount=1 AND p.ReceiptCount=1
 AND d.rd_isPaid=1 AND d.rd_amount>0 AND p.rentLicPay_Amount=d.rd_amount
 AND d.rentLicPay_PaymentDate IS NULL AND p.rentLicPay_PaymentDate IS NOT NULL
 AND (d.added_Date IS NULL OR d.added_Date<@archiveCreated)
 AND (d.edited_Date IS NULL OR d.edited_Date<@archiveCreated)
 AND EXISTS(SELECT 1 FROM dbo.RentLicenses r WHERE r.rentLicenseID=d.rentLicenseID)
 AND NOT EXISTS(SELECT 1 FROM dbo.RentLicensesDetails used
     WHERE used.legacyPaymentID=p.rentLicensePaymentID AND used.rentLicencesDetailsID<>d.rentLicencesDetailsID)
 AND ((d.legacyPaymentID IS NULL AND d.rentLicPay_VouNo IS NULL AND d.rentLicPay_mandoubID IS NULL
       AND d.payment_added_Date IS NULL AND d.payment_edited_Date IS NULL
       AND d.payment_addedBy IS NULL AND d.payment_editedBy IS NULL)
      OR (d.legacyPaymentID=p.rentLicensePaymentID AND NOT EXISTS(
       SELECT d.rentLicPay_VouNo,d.rentLicPay_mandoubID,d.payment_added_Date,d.payment_edited_Date,d.payment_addedBy,d.payment_editedBy
       EXCEPT SELECT p.rentLicPay_VouNo,p.rentLicPay_mandoubID,p.added_Date,p.edited_Date,p.addedBy,p.editedBy)));

UPDATE d SET rentLicPay_PaymentDate=r.PaymentDate
FROM dbo.RentLicensesDetails d JOIN #RecoveredLicencePaymentDates r
 ON r.rentLicencesDetailsID=d.rentLicencesDetailsID;
UPDATE d SET rentLicPay_PaymentDate=r.PaymentDate
FROM #OriginalLicenceDateRecovery d JOIN #RecoveredLicencePaymentDates r
 ON r.rentLicencesDetailsID=d.rentLicencesDetailsID;
IF (SELECT COUNT_BIG(*) FROM #OriginalLicenceDateRecovery)<>(SELECT COUNT_BIG(*) FROM dbo.RentLicensesDetails)
 OR EXISTS(SELECT * FROM #OriginalLicenceDateRecovery EXCEPT SELECT * FROM dbo.RentLicensesDetails)
BEGIN RAISERROR('Payment date recovery verification failed.',16,1); RETURN; END;
DROP TABLE #RecoveredLicencePaymentDates;
DROP TABLE #OriginalLicenceDateRecovery;");
        }
        
        public override void Down()
        {
            throw new NotSupportedException("Recovered historical dates cannot be cleared automatically. Restore the verified backup if a rollback is required.");
        }
    }
}
