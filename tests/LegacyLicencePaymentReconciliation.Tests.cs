using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.IO;
using System.Linq;
using System.Xml.Linq;

// This harness creates and drops only its own random B4/After fixture databases.
// It never selects either configured business catalog and does not run EF migrations.
internal static class LegacyLicencePaymentReconciliationTests
{
    private const string Prefix = "BarakatLegacyReconcileTests_";
    private static int checks;
    private static string masterConnection;
    private static string sourceDatabase;
    private static string targetDatabase;
    private static string targetConnection;
    private static readonly Dictionary<int, int> Expected = new Dictionary<int, int> {
        { 1000, 100 }, { 2000, 200 }, { 3000, 300 }, { 4000, 400 }, { 19000, 1900 },
        { 22000, 2200 }, { 22001, 2201 }, { 24000, 2400 }, { 24001, 2401 },
        { 28000, 2800 }, { 35000, 3500 }, { 37000, 3700 }, { 40000, 4000 },
        { 43000, 4300 }, { 44000, 4400 }
    };
    private static readonly string[] Cases = {
        "stale ID independent of correct rental and billing month", "day 10 bills same month", "day 11 bills next month",
        "December cutoff preserves next billing year", "edited receipt remains frozen", "edited installment remains frozen",
        "new receipt remains frozen", "new installment remains frozen", "duplicate receipt month blocks allocation",
        "duplicate paid/unpaid installment month blocks allocation", "exact amount mismatch blocks allocation",
        "same month different year blocks allocation", "unpaid installment remains unpaid and unlinked",
        "zero amount blocked", "negative amount blocked", "null receipt amount blocked", "null billing date blocked",
        "null installment date blocked", "actual payment date does not choose billing period", "receipt absent in B4 blocked",
        "stationary same-rental occupant blocks destination", "two-way ID swap moves atomically",
        "stationary occupant prunes dependency chain", "moving occupant releases destination",
        "stationary cross-rental occupant blocks destination", "unknown receipt column change blocks allocation",
        "unknown installment column change blocks allocation", "ordinary recovery preserves all audit data",
        "deleted receipt is not recreated", "deleted installment is not recreated", "new duplicate installment blocks old receipt",
        "new duplicate receipt blocks old receipt", "negative matching charge blocked", "correct existing link unchanged",
        "null legacy link recovered", "changed rental business identity blocked", "nonidentity rental edit preserved",
        "null paid flag blocked", "moving last receipt off another paid installment blocked",
        "old paid installment retains alternative receipt coverage", "paid-state dependency chain pruned repeatedly",
        "moving receipt cannot increase existing partial unpaid balance", "zero-charge old installment stays covered",
        "cross-rental old link does not provide report coverage", "old unpaid flag does not permit a larger receipt-based balance"
    };

    private static void Check(bool condition, string message)
    {
        checks++;
        if (!condition) throw new InvalidOperationException(message);
    }

    private static object Sql(string connectionString, string sql, params SqlParameter[] parameters)
    {
        using (var connection = new SqlConnection(connectionString))
        using (var command = new SqlCommand(sql, connection))
        {
            command.Parameters.AddRange(parameters);
            command.CommandTimeout = 120;
            connection.Open();
            return command.ExecuteScalar();
        }
    }

    private static string Connection(string database)
    {
        return new SqlConnectionStringBuilder(masterConnection) { InitialCatalog = database }.ConnectionString;
    }

    private static void SourceSql(string sql)
    {
        Sql(Connection(sourceDatabase), sql);
    }

    private static void TargetSql(string sql)
    {
        Sql(targetConnection, sql);
    }

    private static void CreateSchema(string connectionString)
    {
        Sql(connectionString, @"CREATE TABLE dbo.RentLicenses(
 rentLicenseID int IDENTITY(1,1) NOT NULL PRIMARY KEY,rentLicenseNo nvarchar(50) NULL,
 customerID int NULL,companyLicencesID int NULL,licencesShopID int NULL,rentLicense_date datetime NULL,
 rentLicense_noOfMonths int NULL,rentLicense_from datetime NULL,rentLicense_to datetime NULL,
 rentLicense_RentalAmount real NULL,rentLicense_DamanAmount real NULL,rentLicense_active bit NULL,
 rentLicense_NoOfSeats int NULL,added_Date datetime NULL,edited_Date datetime NULL,addedBy int NULL,editedBy int NULL,
 CustomNote nvarchar(100) NULL);
CREATE TABLE dbo.RentLicensesDetails(
 rentLicencesDetailsID int IDENTITY(1,1) NOT NULL PRIMARY KEY,rentLicenseID int NULL,
 rd_fromDate datetime NULL,rd_toDate datetime NULL,rd_mNo int NULL,rd_amount real NULL,rd_isPaid bit NULL,
 added_Date datetime NULL,edited_Date datetime NULL,addedBy int NULL,editedBy int NULL,CustomNote nvarchar(100) NULL);
CREATE TABLE dbo.RentLicensesPayment(
 rentLicensePaymentID int IDENTITY(1,1) NOT NULL PRIMARY KEY,rentLicenseID int NULL,rentLicencesDetailsID int NULL,
 rentLicPay_VouNo nvarchar(50) NULL,rentLicPay_Amount real NULL,rentLicPay_ForDate datetime NULL,
 rentLicPay_PaymentDate datetime NULL,rentLicPay_mandoubID int NULL,
 added_Date datetime NULL,edited_Date datetime NULL,addedBy int NULL,editedBy int NULL,CustomNote nvarchar(100) NULL);");
    }

    private static void AddRental(string connectionString, int id)
    {
        Sql(connectionString, @"SET IDENTITY_INSERT dbo.RentLicenses ON;
INSERT dbo.RentLicenses(rentLicenseID,rentLicenseNo,customerID,companyLicencesID,licencesShopID,rentLicense_from,rentLicense_to,rentLicense_noOfMonths,rentLicense_active,added_Date,edited_Date,addedBy,editedBy,CustomNote)
VALUES(@id,@number,11,12,13,'20250101','20261231',24,1,'20170101','20170201',2,3,N'Keep rental');
SET IDENTITY_INSERT dbo.RentLicenses OFF;", new SqlParameter("@id", id), new SqlParameter("@number", "R-" + id));
    }

    private static void AddDetail(string connectionString, int id, int rental, string date, bool paid)
    {
        Sql(connectionString, @"SET IDENTITY_INSERT dbo.RentLicensesDetails ON;
INSERT dbo.RentLicensesDetails(rentLicencesDetailsID,rentLicenseID,rd_fromDate,rd_toDate,rd_mNo,rd_amount,rd_isPaid,added_Date,edited_Date,addedBy,editedBy,CustomNote)
VALUES(@id,@rental,@date,DATEADD(day,-1,DATEADD(month,1,@date)),MONTH(@date),40,@paid,'20180101','20180201',2,3,N'Keep detail');
SET IDENTITY_INSERT dbo.RentLicensesDetails OFF;",
            new SqlParameter("@id", id), new SqlParameter("@rental", rental), new SqlParameter("@paid", paid),
            new SqlParameter("@date", DateTime.ParseExact(date, "yyyyMMdd", null)));
    }

    private static void AddReceipt(string connectionString, int id, int rental, int? detail, string billingDate)
    {
        Sql(connectionString, @"SET IDENTITY_INSERT dbo.RentLicensesPayment ON;
INSERT dbo.RentLicensesPayment(rentLicensePaymentID,rentLicenseID,rentLicencesDetailsID,rentLicPay_VouNo,rentLicPay_Amount,rentLicPay_ForDate,rentLicPay_PaymentDate,rentLicPay_mandoubID,added_Date,edited_Date,addedBy,editedBy,CustomNote)
VALUES(@id,@rental,@detail,@voucher,40,@billing,'20250201',7,'20190101','20190201',4,5,N'Keep receipt');
SET IDENTITY_INSERT dbo.RentLicensesPayment OFF;",
            new SqlParameter("@id", id), new SqlParameter("@rental", rental),
            new SqlParameter("@detail", detail.HasValue ? (object)detail.Value : DBNull.Value),
            new SqlParameter("@voucher", "TEST-" + id), new SqlParameter("@billing", DateTime.ParseExact(billingDate, "yyyyMMdd", null)));
    }

    private static void Fixture()
    {
        string sourceConnection = Connection(sourceDatabase);
        CreateSchema(sourceConnection);
        CreateSchema(targetConnection);
        for (int id = 1; id <= Cases.Length; id++)
        {
            AddRental(sourceConnection, id);
            if (id != 8) AddDetail(sourceConnection, id * 100, id, "20250101", id != 13);
            if (id != 7 && id != 20) AddReceipt(sourceConnection, id * 1000, id, id == 35 ? (int?)null : 900000 + id, "20250115");
        }
        AddRental(sourceConnection, 901);
        AddReceipt(sourceConnection, 9001, 9, 999999, "20250120");
        AddDetail(sourceConnection, 1001, 10, "20250105", false);
        AddReceipt(sourceConnection, 21001, 21, 2100, "20250315");
        AddDetail(sourceConnection, 2201, 22, "20250201", true);
        AddReceipt(sourceConnection, 22001, 22, 2200, "20250215");
        AddDetail(sourceConnection, 2301, 23, "20250201", true);
        AddReceipt(sourceConnection, 23001, 23, 2300, "20250215");
        AddReceipt(sourceConnection, 23002, 23, 2301, "20250315");
        AddDetail(sourceConnection, 2401, 24, "20250201", true);
        AddReceipt(sourceConnection, 24001, 24, 2400, "20250215");
        AddReceipt(sourceConnection, 25001, 901, 2500, "20250315");
        AddDetail(sourceConnection, 3901, 39, "20250201", true);
        AddDetail(sourceConnection, 4001, 40, "20250201", true);
        AddReceipt(sourceConnection, 40001, 40, 4001, "20250315");
        AddDetail(sourceConnection, 4101, 41, "20250201", true);
        AddDetail(sourceConnection, 4102, 41, "20250301", true);
        AddReceipt(sourceConnection, 41001, 41, 4102, "20250215");
        AddDetail(sourceConnection, 4201, 42, "20250201", true);
        AddDetail(sourceConnection, 4301, 43, "20250201", true);
        AddDetail(sourceConnection, 4401, 901, "20250201", true);
        AddDetail(sourceConnection, 4501, 45, "20250201", false);
        SourceSql(@"UPDATE dbo.RentLicensesDetails SET rd_fromDate='20250110' WHERE rentLicencesDetailsID=200;
UPDATE dbo.RentLicensesDetails SET rd_fromDate='20250111' WHERE rentLicencesDetailsID=300;
UPDATE dbo.RentLicensesDetails SET rd_fromDate='20251211',rd_toDate='20260110',rd_mNo=12 WHERE rentLicencesDetailsID=400;
UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate='20250215' WHERE rentLicensePaymentID=3000;
UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate='20260115' WHERE rentLicensePaymentID=4000;
UPDATE dbo.RentLicensesPayment SET rentLicPay_Amount=45 WHERE rentLicensePaymentID=11000;
UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate='20240115' WHERE rentLicensePaymentID=12000;
UPDATE dbo.RentLicensesPayment SET rentLicPay_Amount=0 WHERE rentLicensePaymentID=14000;
UPDATE dbo.RentLicensesDetails SET rd_amount=0 WHERE rentLicencesDetailsID=1400;
UPDATE dbo.RentLicensesPayment SET rentLicPay_Amount=-40 WHERE rentLicensePaymentID IN(15000,33000);
UPDATE dbo.RentLicensesDetails SET rd_amount=-40 WHERE rentLicencesDetailsID=3300;
UPDATE dbo.RentLicensesPayment SET rentLicPay_Amount=NULL WHERE rentLicensePaymentID=16000;
UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate=NULL WHERE rentLicensePaymentID=17000;
UPDATE dbo.RentLicensesDetails SET rd_fromDate=NULL WHERE rentLicencesDetailsID=1800;
UPDATE dbo.RentLicensesPayment SET rentLicPay_PaymentDate='20291231' WHERE rentLicensePaymentID=19000;
UPDATE dbo.RentLicensesPayment SET rentLicencesDetailsID=2201 WHERE rentLicensePaymentID=22000;
UPDATE dbo.RentLicensesPayment SET rentLicencesDetailsID=3400 WHERE rentLicensePaymentID=34000;
UPDATE dbo.RentLicensesDetails SET rd_isPaid=NULL WHERE rentLicencesDetailsID=3800;
UPDATE dbo.RentLicensesPayment SET rentLicencesDetailsID=3901 WHERE rentLicensePaymentID=39000;
UPDATE dbo.RentLicensesPayment SET rentLicencesDetailsID=4001 WHERE rentLicensePaymentID=40000;
UPDATE dbo.RentLicensesPayment SET rentLicencesDetailsID=4101 WHERE rentLicensePaymentID=41000;
UPDATE dbo.RentLicensesPayment SET rentLicencesDetailsID=4201 WHERE rentLicensePaymentID=42000;
UPDATE dbo.RentLicensesPayment SET rentLicencesDetailsID=4301 WHERE rentLicensePaymentID=43000;
UPDATE dbo.RentLicensesPayment SET rentLicencesDetailsID=4401 WHERE rentLicensePaymentID=44000;
UPDATE dbo.RentLicensesPayment SET rentLicencesDetailsID=4501 WHERE rentLicensePaymentID=45000;
UPDATE dbo.RentLicensesDetails SET rd_amount=100 WHERE rentLicencesDetailsID=4201;
UPDATE dbo.RentLicensesDetails SET rd_amount=0 WHERE rentLicencesDetailsID=4301;");
        foreach (string table in new[] { "RentLicenses", "RentLicensesDetails", "RentLicensesPayment" })
        {
            string columns = Convert.ToString(Sql(targetConnection, "SELECT STUFF((SELECT ','+QUOTENAME(name) FROM sys.columns WHERE object_id=OBJECT_ID(@table) ORDER BY column_id FOR XML PATH('')),1,1,'')", new SqlParameter("@table", "dbo." + table)));
            TargetSql("SET IDENTITY_INSERT dbo." + table + " ON; INSERT dbo." + table + "(" + columns + ") SELECT " + columns + " FROM [" + sourceDatabase + "].dbo." + table + "; SET IDENTITY_INSERT dbo." + table + " OFF;");
        }
        AddReceipt(targetConnection, 7000, 7, 900007, "20250115");
        AddReceipt(targetConnection, 20000, 20, 900020, "20250115");
        AddDetail(targetConnection, 800, 8, "20250101", true);
        AddDetail(targetConnection, 3101, 31, "20250108", false);
        AddReceipt(targetConnection, 32001, 32, 999999, "20250120");
        TargetSql(@"UPDATE dbo.RentLicensesPayment SET rentLicPay_VouNo=N'Edited after B4',edited_Date='20261012' WHERE rentLicensePaymentID=5000;
UPDATE dbo.RentLicensesDetails SET edited_Date='20261012' WHERE rentLicencesDetailsID=600;
UPDATE dbo.RentLicensesPayment SET CustomNote=N'User edited unknown receipt field' WHERE rentLicensePaymentID=26000;
UPDATE dbo.RentLicensesDetails SET CustomNote=N'User edited unknown detail field' WHERE rentLicencesDetailsID=2700;
DELETE dbo.RentLicensesPayment WHERE rentLicensePaymentID=29000;
DELETE dbo.RentLicensesDetails WHERE rentLicencesDetailsID=3000;
UPDATE dbo.RentLicenses SET customerID=99 WHERE rentLicenseID=36;
UPDATE dbo.RentLicenses SET rentLicense_active=0,edited_Date='20261012',CustomNote=N'Preserve later rental header edit' WHERE rentLicenseID=37;");
    }

    private static string Rows(string connectionString, string table, bool omitLink, bool omitAmount = false)
    {
        string columns = omitLink ? "rentLicensePaymentID,rentLicenseID,rentLicPay_VouNo,rentLicPay_Amount,rentLicPay_ForDate,rentLicPay_PaymentDate,rentLicPay_mandoubID,added_Date,edited_Date,addedBy,editedBy,CustomNote" : "*";
        if (omitAmount) columns = columns.Replace(",rentLicPay_Amount", "");
        string key = table == "RentLicenses" ? "rentLicenseID" : table == "RentLicensesDetails" ? "rentLicencesDetailsID" : "rentLicensePaymentID";
        return Convert.ToString(Sql(connectionString, "SELECT " + columns + " FROM dbo." + table + " ORDER BY " + key + " FOR XML RAW"));
    }

    private static Dictionary<string, string> Snapshot()
    {
        var result = new Dictionary<string, string>();
        foreach (string table in new[] { "RentLicenses", "RentLicensesDetails", "RentLicensesPayment" })
        {
            result.Add("Source" + table, Rows(Connection(sourceDatabase), table, false));
            result.Add("Target" + table, Rows(targetConnection, table, false));
        }
        result.Add("TargetPaymentsExceptLink", Rows(targetConnection, "RentLicensesPayment", true));
        result.Add("TargetPaymentsExceptLinkAndAmount", Rows(targetConnection, "RentLicensesPayment", true, true));
        return result;
    }

    private static void Unchanged(Dictionary<string, string> before, bool linksMayChange, string name, bool amountsMayChange = false)
    {
        var after = Snapshot();
        foreach (var entry in before)
            if ((!linksMayChange || entry.Key != "TargetRentLicensesPayment") && (!amountsMayChange || entry.Key != "TargetPaymentsExceptLink"))
                Check(after[entry.Key] == entry.Value, name + ": " + entry.Key);
    }

    private static void Rejected(Action action, string name)
    {
        bool rejected = false;
        try { action(); }
        catch (Exception error)
        {
            if (!(error is SqlException) && !(error is InvalidOperationException) && !(error is ArgumentException)
                && !(error is InvalidDataException) && !(error is DataException)) throw;
            rejected = true;
        }
        Check(rejected, name);
    }

    private static HashSet<int> CoveredPaidDetails()
    {
        var result = new HashSet<int>();
        using (var connection = new SqlConnection(targetConnection))
        using (var command = new SqlCommand(@"SELECT d.rentLicencesDetailsID FROM dbo.RentLicensesDetails d
JOIN dbo.RentLicensesPayment p ON p.rentLicencesDetailsID=d.rentLicencesDetailsID AND p.rentLicenseID=d.rentLicenseID
WHERE d.rd_isPaid=1 AND d.rd_amount>0
GROUP BY d.rentLicencesDetailsID,d.rd_amount HAVING SUM(CONVERT(float,p.rentLicPay_Amount))>=d.rd_amount", connection))
        {
            connection.Open();
            using (var reader = command.ExecuteReader())
                while (reader.Read()) result.Add(reader.GetInt32(0));
        }
        return result;
    }

    private static void VerifyAllLinks(DataSet original)
    {
        var oldLinks = original.Tables["TargetPayments"].Rows.Cast<DataRow>()
            .ToDictionary(r => (int)r["rentLicensePaymentID"], r => r["rentLicencesDetailsID"]);
        using (var connection = new SqlConnection(targetConnection))
        using (var command = new SqlCommand("SELECT rentLicensePaymentID,rentLicencesDetailsID FROM dbo.RentLicensesPayment", connection))
        {
            connection.Open();
            using (var reader = command.ExecuteReader())
                while (reader.Read())
                {
                    int id = reader.GetInt32(0);
                    object expected = Expected.ContainsKey(id) ? (object)Expected[id] : oldLinks[id];
                    Check(Object.Equals(reader.GetValue(1), expected), "only approved receipt link changes for " + id);
                }
        }
    }

    private static Dictionary<int, decimal> LegacyReportBalances()
    {
        var result = new Dictionary<int, decimal>();
        using (var connection = new SqlConnection(targetConnection))
        using (var command = new SqlCommand(@"SELECT d.rentLicencesDetailsID,
 CASE WHEN d.rd_amount-ISNULL(SUM(CONVERT(float,p.rentLicPay_Amount)),0)>0
 THEN d.rd_amount-ISNULL(SUM(CONVERT(float,p.rentLicPay_Amount)),0) ELSE 0 END AS Remaining
FROM dbo.RentLicensesDetails d LEFT JOIN dbo.RentLicensesPayment p
 ON p.rentLicencesDetailsID=d.rentLicencesDetailsID AND p.rentLicenseID=d.rentLicenseID
WHERE d.rd_amount>0 GROUP BY d.rentLicencesDetailsID,d.rd_amount", connection))
        {
            connection.Open();
            using (var reader = command.ExecuteReader())
                while (reader.Read()) result.Add(reader.GetInt32(0), Convert.ToDecimal(reader.GetValue(1)));
        }
        return result;
    }

    private static void VerifyPlan(DataSet package)
    {
        var plan = package.Tables["Plan"];
        Check(plan != null, "preview returns reviewable plan");
        Check(plan.Rows.Count == Expected.Count, "plan contains only expected unique supported corrections");
        var planned = plan.Rows.Cast<DataRow>().ToDictionary(r => (int)r["PaymentId"], r => (int)r["NewDetailId"]);
        foreach (var expected in Expected)
            Check(planned.ContainsKey(expected.Key) && planned[expected.Key] == expected.Value, "planned receipt " + expected.Key + " maps to supported installment " + expected.Value);
        for (int id = 1; id <= Cases.Length; id++)
        {
            Check(planned.ContainsKey(id * 1000) == Expected.ContainsKey(id * 1000), Cases[id - 1]);
            Console.WriteLine("PASS: " + Cases[id - 1]);
        }
        Check(plan.Rows.Cast<DataRow>().Single(r => (int)r["PaymentId"] == 35000).IsNull("OldDetailId"), "plan preserves original null link");
        Check(package.Tables.Contains("Meta"), "package includes database identity metadata");
        foreach (string table in new[] { "SourceRentals", "SourceDetails", "SourcePayments", "TargetRentals", "TargetDetails", "TargetPayments" })
            Check(package.Tables.Contains(table), "package includes complete " + table + " before snapshot");
    }

    private static void Verify(string packageFile)
    {
        Fixture();
        var before = Snapshot();
        var coveredBefore = CoveredPaidDetails();
        var balancesBefore = LegacyReportBalances();
        var package = LegacyLicencePaymentReconciliation.Preview(targetConnection, sourceDatabase);
        Unchanged(before, false, "preview performs no database writes");
        VerifyPlan(package);
        LegacyLicencePaymentReconciliation.SavePackage(package, packageFile);
        package = LegacyLicencePaymentReconciliation.LoadPackage(packageFile);
        VerifyPlan(package);

        var tampered = package.Copy();
        tampered.Tables["Plan"].Rows[0]["NewDetailId"] = 999999;
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, tampered, false), "tampered destination rejected");
        Unchanged(before, false, "tampered package leaves both databases unchanged");
        tampered = package.Copy();
        tampered.Tables["Plan"].Rows.RemoveAt(0);
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, tampered, false), "incomplete tampered plan rejected");
        Unchanged(before, false, "removed plan row leaves both databases unchanged");
        foreach (string column in new[] { "SourceDatabase", "TargetDatabase", "Server" })
        {
            tampered = package.Copy();
            tampered.Tables["Meta"].Rows[0][column] = "Wrong-" + column;
            Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, tampered, false), "package " + column + " mismatch rejected");
            Unchanged(before, false, "database identity mismatch leaves both databases unchanged");
        }
        tampered = package.Copy();
        tampered.Tables["TargetPayments"].Rows[0]["CustomNote"] = "Tampered evidence";
        tampered.Tables.Remove("Plan");
        tampered.Tables.Add(LegacyLicencePaymentReconciliation.Plan(tampered));
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, tampered, false), "recomputed plan cannot hide snapshot tampering");
        Unchanged(before, false, "snapshot tampering leaves both databases unchanged");
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, true), "rollback before apply rejected");
        Unchanged(before, false, "early rollback rejection leaves both databases unchanged");

        SourceSql("UPDATE dbo.RentLicensesPayment SET CustomNote=N'B4 changed after review' WHERE rentLicensePaymentID=1000;");
        var drift = Snapshot();
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "B4 drift after preview rejected");
        Unchanged(drift, false, "B4 drift rejection leaves concurrent data unchanged");
        SourceSql("UPDATE dbo.RentLicensesPayment SET CustomNote=N'Keep receipt' WHERE rentLicensePaymentID=1000;");

        TargetSql("UPDATE dbo.RentLicensesPayment SET CustomNote=N'After changed after review' WHERE rentLicensePaymentID=1000;");
        drift = Snapshot();
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "After drift after preview rejected");
        Unchanged(drift, false, "After drift rejection leaves concurrent data unchanged");
        TargetSql("UPDATE dbo.RentLicensesPayment SET CustomNote=N'Keep receipt' WHERE rentLicensePaymentID=1000;");

        LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false);
        Unchanged(before, true, "apply changes only target receipt detail IDs");
        VerifyAllLinks(package);
        Check(coveredBefore.IsSubsetOf(CoveredPaidDetails()), "independent legacy report query confirms no previously covered paid installment becomes unpaid");
        var balancesAfter = LegacyReportBalances();
        foreach (var balance in balancesBefore)
            Check(balancesAfter.ContainsKey(balance.Key) && balancesAfter[balance.Key] <= balance.Value,
                "independent legacy report balance does not increase for installment " + balance.Key);
        foreach (var expected in Expected)
            Check(Convert.ToInt32(Sql(targetConnection, "SELECT rentLicencesDetailsID FROM dbo.RentLicensesPayment WHERE rentLicensePaymentID=@id", new SqlParameter("@id", expected.Key))) == expected.Value,
                "applied expected receipt allocation " + expected.Key);
        var applied = Snapshot();
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "stale package cannot be applied twice");
        Unchanged(applied, false, "repeat apply rejection preserves current state");
        var clean = LegacyLicencePaymentReconciliation.Preview(targetConnection, sourceDatabase);
        Check(clean.Tables["Plan"].Rows.Count == 0, "fresh preview after correction proposes no repeated updates");
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, clean, false), "empty fresh plan refuses unnecessary correction run");
        Unchanged(applied, false, "empty plan rejection preserves current state");

        TargetSql("UPDATE dbo.RentLicensesPayment SET CustomNote=N'New user edit after correction' WHERE rentLicensePaymentID=1000;");
        drift = Snapshot();
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, true), "rollback refuses to overwrite a subsequent user edit");
        Unchanged(drift, false, "rollback conflict preserves subsequent user edit");
        TargetSql("UPDATE dbo.RentLicensesPayment SET CustomNote=N'Keep receipt' WHERE rentLicensePaymentID=1000;");
        LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, true);
        Unchanged(before, false, "rollback restores every original row and null link exactly");

        TargetSql(@"CREATE TRIGGER RejectTestReceiptCorrection ON dbo.RentLicensesPayment AFTER UPDATE AS
BEGIN RAISERROR('TEST: receipt update rejected',16,1); ROLLBACK TRANSACTION; END;");
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "enabled receipt trigger rejected before correction");
        Unchanged(before, false, "trigger preflight preserves every receipt");
        TargetSql("DROP TRIGGER dbo.RejectTestReceiptCorrection;");
        TargetSql(@"CREATE TRIGGER AlterTestReceiptAmount ON dbo.RentLicensesPayment AFTER UPDATE AS
BEGIN SET NOCOUNT ON; UPDATE p SET rentLicPay_Amount=99 FROM dbo.RentLicensesPayment p JOIN inserted i ON i.rentLicensePaymentID=p.rentLicensePaymentID; END;");
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "enabled monetary trigger rejected before correction");
        Unchanged(before, false, "monetary trigger preflight preserves every value");
        TargetSql("DROP TRIGGER dbo.AlterTestReceiptAmount;");
        TargetSql("ALTER TABLE dbo.RentLicensesPayment WITH CHECK ADD CONSTRAINT CK_TestRejectCorrectedLink CHECK (rentLicensePaymentID<>1000 OR rentLicencesDetailsID<>100);");
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "constraint rejection aborts set-based receipt correction");
        Unchanged(before, false, "constraint failure rolls back every proposed correction");
        TargetSql("ALTER TABLE dbo.RentLicensesPayment DROP CONSTRAINT CK_TestRejectCorrectedLink;");
        LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false);
        Unchanged(before, true, "retry after trigger removal preserves protected values");
        LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, true);
        Unchanged(before, false, "final rollback leaves exact starting values");

        var legacy = package.Copy();
        Check(Convert.ToString(legacy.Tables["Meta"].Rows[0]["AmountPolicy"]) == "Receipt", "default policy remains receipt amount");
        Check(legacy.Tables["Plan"].Columns.Count == 4, "default plan retains its four original columns");
        legacy.Tables["Meta"].Columns.Remove("AmountPolicy");
        LegacyLicencePaymentReconciliation.SavePackage(legacy, packageFile + ".legacy.xml");
        legacy = LegacyLicencePaymentReconciliation.LoadPackage(packageFile + ".legacy.xml");
        LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, legacy, false);
        Unchanged(before, true, "legacy package without amount policy applies link changes only");
        VerifyAllLinks(legacy);
        LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, legacy, true);
        Unchanged(before, false, "legacy package without amount policy rolls back exactly");
        Console.WriteLine("PASS: default receipt policy and legacy package compatibility");
    }

    private static void VerifyAuthoritativeAmounts(string packageFile)
    {
        // The previous phase leaves both fixture databases exactly at their starting values.
        foreach (string connectionString in new[] { Connection(sourceDatabase), targetConnection })
        {
            Sql(connectionString, @"UPDATE dbo.RentLicensesPayment SET rentLicPay_Amount=45 WHERE rentLicensePaymentID IN(5000,34000);");
            foreach (int id in new[] { 46, 47, 48, 49, 50 })
            {
                AddRental(connectionString, id);
                AddDetail(connectionString, id * 100, id, "20250101", true);
                AddReceipt(connectionString, id * 1000, id, 900000 + id, "20250115");
            }
            AddDetail(connectionString, 4701, 47, "20250201", true);
            AddDetail(connectionString, 4801, 48, "20250201", true);
            AddReceipt(connectionString, 48001, 48, 4800, "20250215");
            Sql(connectionString, @"UPDATE dbo.RentLicensesDetails SET rd_amount=60 WHERE rentLicencesDetailsID IN(4600,4701,4800);
UPDATE dbo.RentLicensesPayment SET rentLicencesDetailsID=4701,rentLicPay_Amount=60 WHERE rentLicensePaymentID=47000;
UPDATE dbo.RentLicensesPayment SET rentLicencesDetailsID=4801 WHERE rentLicensePaymentID=48000;
UPDATE dbo.RentLicensesPayment SET rentLicPay_Amount=60 WHERE rentLicensePaymentID=48001;
UPDATE dbo.RentLicensesPayment SET rentLicencesDetailsID=4900,rentLicPay_Amount=20 WHERE rentLicensePaymentID=49000;
UPDATE dbo.RentLicensesPayment SET rentLicPay_Amount=40.125 WHERE rentLicensePaymentID=50000;
UPDATE dbo.RentLicensesDetails SET rd_amount=45.875 WHERE rentLicencesDetailsID=5000;");
        }
        TargetSql("UPDATE dbo.RentLicensesDetails SET rd_amount=45 WHERE rentLicencesDetailsID=600; UPDATE dbo.RentLicensesPayment SET rentLicPay_Amount=45 WHERE rentLicensePaymentID=7000;");
        var expected = new Dictionary<int, int>(Expected) {
            { 11000, 1100 }, { 34000, 3400 }, { 46000, 4600 },
            { 48000, 4800 }, { 48001, 4801 }, { 49000, 4900 }, { 50000, 5000 }
        };
        var before = Snapshot();
        var balancesBefore = LegacyReportBalances();
        var package = LegacyLicencePaymentReconciliation.Preview(targetConnection, sourceDatabase, true);
        Unchanged(before, false, "installment amount preview performs no writes");
        Check(Convert.ToString(package.Tables["Meta"].Rows[0]["AmountPolicy"]) == "Installment", "explicit amount policy stored in package");
        var plan = package.Tables["Plan"];
        Check(plan.Columns.Count == 6 && plan.Columns[4].ColumnName == "OldAmount" && plan.Columns[5].ColumnName == "NewAmount", "authoritative plan adds old/new amount after original columns");
        Check(plan.Columns["OldAmount"].DataType == typeof(float) && plan.Columns["NewAmount"].DataType == typeof(float), "amount evidence retains SQL real precision");
        Check(plan.Rows.Count == expected.Count, "amount policy proposes only verified corrections");
        var planned = plan.Rows.Cast<DataRow>().ToDictionary(r => (int)r["PaymentId"]);
        var receipts = package.Tables["TargetPayments"].Rows.Cast<DataRow>().ToDictionary(r => (int)r["rentLicensePaymentID"]);
        var details = package.Tables["TargetDetails"].Rows.Cast<DataRow>().ToDictionary(r => (int)r["rentLicencesDetailsID"]);
        foreach (var item in expected)
        {
            Check(planned.ContainsKey(item.Key) && (int)planned[item.Key]["NewDetailId"] == item.Value, "authoritative month/rental destination for " + item.Key);
            Check(Object.Equals(planned[item.Key]["OldAmount"], receipts[item.Key]["rentLicPay_Amount"]), "original receipt amount retained for " + item.Key);
            Check(Object.Equals(planned[item.Key]["NewAmount"], details[item.Value]["rd_amount"]), "installment amount is authoritative for " + item.Key);
        }
        foreach (int blocked in new[] { 5000,6000,7000,9000,10000,13000,14000,15000,16000,21000,25000,42000,45000,47000 })
            Check(!planned.ContainsKey(blocked), "amount policy preserves frozen/ambiguous/nonpositive/unsafe receipt " + blocked);
        Check(Object.Equals(planned[34000]["OldDetailId"], planned[34000]["NewDetailId"]) && (float)planned[34000]["OldAmount"] == 45f && (float)planned[34000]["NewAmount"] == 40f, "correct existing link supports amount-only reduction");
        Check(Object.Equals(planned[49000]["OldDetailId"], planned[49000]["NewDetailId"]) && (float)planned[49000]["OldAmount"] == 20f && (float)planned[49000]["NewAmount"] == 40f, "correct existing link supports amount-only increase");
        Check(planned.ContainsKey(48000) && planned.ContainsKey(48001), "cycle safety uses final installment amounts for replacement coverage");
        Check((float)planned[50000]["NewAmount"] == 45.875f, "fractional installment amount copied without rounding to integer");

        LegacyLicencePaymentReconciliation.SavePackage(package, packageFile);
        package = LegacyLicencePaymentReconciliation.LoadPackage(packageFile);
        Check(Convert.ToString(package.Tables["Meta"].Rows[0]["AmountPolicy"]) == "Installment" && package.Tables["Plan"].Columns["NewAmount"].DataType == typeof(float), "saved package preserves authoritative policy and real amount type");
        foreach (string column in new[] { "OldAmount", "NewAmount" })
        {
            var tampered = package.Copy();
            tampered.Tables["Plan"].Rows[0][column] = 999f;
            Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, tampered, false), "tampered " + column + " rejected");
            Unchanged(before, false, "amount evidence tamper rejection preserves both databases");
        }
        foreach (string policy in new[] { "Receipt", "Unknown" })
        {
            var tampered = package.Copy();
            tampered.Tables["Meta"].Rows[0]["AmountPolicy"] = policy;
            Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, tampered, false), "tampered amount policy rejected: " + policy);
            Unchanged(before, false, "amount policy tamper rejection preserves both databases");
        }
        var missingPolicy = package.Copy();
        missingPolicy.Tables["Meta"].Columns.Remove("AmountPolicy");
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, missingPolicy, false), "authoritative plan cannot masquerade as old package without policy");
        Unchanged(before, false, "missing amount policy rejects without writes");

        SourceSql("UPDATE dbo.RentLicensesPayment SET rentLicPay_Amount=41 WHERE rentLicensePaymentID=46000;");
        var drift = Snapshot();
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "source amount drift since preview rejected");
        Unchanged(drift, false, "source amount drift remains untouched");
        SourceSql("UPDATE dbo.RentLicensesPayment SET rentLicPay_Amount=40 WHERE rentLicensePaymentID=46000;");
        TargetSql("UPDATE dbo.RentLicensesDetails SET rd_amount=61 WHERE rentLicencesDetailsID=4600;");
        drift = Snapshot();
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "authoritative installment amount drift rejected");
        Unchanged(drift, false, "installment amount drift remains untouched");
        TargetSql("UPDATE dbo.RentLicensesDetails SET rd_amount=60 WHERE rentLicencesDetailsID=4600;");
        TargetSql("ALTER TABLE dbo.RentLicensesPayment WITH CHECK ADD CONSTRAINT CK_TestRejectCorrectedAmount CHECK (rentLicensePaymentID<>34000 OR rentLicPay_Amount<>40);");
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "amount constraint aborts atomic link and amount correction");
        Unchanged(before, false, "amount constraint failure rolls back every link and amount");
        TargetSql("ALTER TABLE dbo.RentLicensesPayment DROP CONSTRAINT CK_TestRejectCorrectedAmount;");

        LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false);
        Unchanged(before, true, "authoritative apply changes only approved target links and amounts", true);
        var actual = LegacyLicencePaymentReconciliation.Preview(targetConnection, sourceDatabase, true);
        Check(actual.Tables["Plan"].Rows.Count == 0, "fresh authoritative preview contains no repeated corrections");
        var actualPayments = actual.Tables["TargetPayments"].Rows.Cast<DataRow>().ToDictionary(r => (int)r["rentLicensePaymentID"]);
        foreach (DataRow original in package.Tables["TargetPayments"].Rows)
        {
            int id = (int)original["rentLicensePaymentID"];
            foreach (DataColumn column in original.Table.Columns)
            {
                object value = original[column];
                if (expected.ContainsKey(id) && column.ColumnName == "rentLicencesDetailsID") value = expected[id];
                if (expected.ContainsKey(id) && column.ColumnName == "rentLicPay_Amount") value = details[expected[id]]["rd_amount"];
                Check(Object.Equals(actualPayments[id][column.ColumnName], value), "exact approved receipt result " + id + "/" + column.ColumnName);
            }
        }
        var balancesAfter = LegacyReportBalances();
        foreach (var balance in balancesBefore)
            Check(balancesAfter[balance.Key] <= balance.Value, "authoritative amount correction cannot increase balance for " + balance.Key);
        var applied = Snapshot();
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "authoritative package replay rejected");
        Unchanged(applied, false, "authoritative replay leaves results unchanged");
        TargetSql("UPDATE dbo.RentLicensesPayment SET rentLicPay_Amount=41 WHERE rentLicensePaymentID=34000;");
        drift = Snapshot();
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, true), "rollback cannot overwrite subsequent receipt amount edit");
        Unchanged(drift, false, "subsequent amount edit preserved on rollback conflict");
        TargetSql("UPDATE dbo.RentLicensesPayment SET rentLicPay_Amount=40 WHERE rentLicensePaymentID=34000;");
        LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, true);
        Unchanged(before, false, "authoritative rollback restores exact original amounts and links");
        Console.WriteLine("PASS: authoritative installment amounts, amount-only corrections, precision, guards, atomic failure, rollback and legacy policy compatibility");
    }

    private static void VerifyExactPackageResult(DataSet package, string name)
    {
        var expected = package.Copy();
        var expectedPayments = expected.Tables["TargetPayments"].Rows.Cast<DataRow>().ToDictionary(r => (int)r["rentLicensePaymentID"]);
        foreach (DataRow change in package.Tables["Plan"].Rows)
        {
            var row = expectedPayments[(int)change["PaymentId"]];
            row["rentLicencesDetailsID"] = change["NewDetailId"];
            if (change.Table.Columns.Contains("NewAmount")) row["rentLicPay_Amount"] = change["NewAmount"];
            if (change.Table.Columns.Contains("NewForDate")) row["rentLicPay_ForDate"] = change["NewForDate"];
        }
        if (package.Tables.Contains("DetailDatePlan"))
        {
            var expectedDetails = expected.Tables["TargetDetails"].Rows.Cast<DataRow>().ToDictionary(r => (int)r["rentLicencesDetailsID"]);
            foreach (DataRow change in package.Tables["DetailDatePlan"].Rows)
            {
                expectedDetails[(int)change["DetailId"]]["rd_fromDate"] = change["NewFromDate"];
                expectedDetails[(int)change["DetailId"]]["rd_toDate"] = change["NewToDate"];
            }
        }
        if (package.Tables.Contains("PaidFlagPlan"))
        {
            var expectedDetails = expected.Tables["TargetDetails"].Rows.Cast<DataRow>().ToDictionary(r => (int)r["rentLicencesDetailsID"]);
            foreach (DataRow change in package.Tables["PaidFlagPlan"].Rows)
                expectedDetails[(int)change["DetailId"]]["rd_isPaid"] = change["NewIsPaid"];
        }
        var actual = LegacyLicencePaymentReconciliation.Preview(targetConnection, sourceDatabase);
        foreach (string prefix in new[] { "Source", "Target" })
            foreach (string suffix in new[] { "Rentals", "Details", "Payments" })
            {
                string table = prefix + suffix;
                string key = suffix == "Rentals" ? "rentLicenseID" : suffix == "Details" ? "rentLicencesDetailsID" : "rentLicensePaymentID";
                Check(expected.Tables[table].Rows.Count == actual.Tables[table].Rows.Count, name + ": row count " + table);
                var actualRows = actual.Tables[table].Rows.Cast<DataRow>().ToDictionary(r => (int)r[key]);
                foreach (DataRow row in expected.Tables[table].Rows)
                    Check(row.Table.Columns.Cast<DataColumn>().All(c => Object.Equals(row[c], actualRows[(int)row[key]][c.ColumnName])),
                        name + ": exact complete row " + table + "/" + row[key]);
            }
    }

    private static void VerifyExplicitBillingDates(string packageFile)
    {
        foreach (string connectionString in new[] { Connection(sourceDatabase), targetConnection })
        {
            for (int id = 60; id <= 69; id++) AddRental(connectionString, id);
            AddDetail(connectionString, 6000, 60, "20250101", true);
            AddDetail(connectionString, 6001, 60, "20250201", true);
            AddDetail(connectionString, 6002, 60, "20250301", true);
            AddReceipt(connectionString, 60000, 60, 6000, "20250115");
            AddReceipt(connectionString, 60001, 60, 6002, "20250115");
            AddReceipt(connectionString, 60002, 60, 6001, "20250315");
            AddDetail(connectionString, 6101, 61, "20240201", true);
            AddDetail(connectionString, 6201, 62, "20250201", true);
            AddReceipt(connectionString, 61000, 61, 906100, "20250131");
            AddReceipt(connectionString, 62000, 62, 906200, "20250131");
            for (int id = 63; id <= 68; id++)
            {
                AddDetail(connectionString, id * 100 + 1, id, "20250201", id != 66);
                if (id != 65) AddReceipt(connectionString, id * 1000, id, 900000 + id, "20250115");
            }
            AddReceipt(connectionString, 67001, 67, 6701, "20250215");
            AddReceipt(connectionString, 68001, 68, 6801, "20250315");
            AddDetail(connectionString, 6900, 69, "20250101", true);
            AddDetail(connectionString, 6901, 69, "20250201", true);
            AddReceipt(connectionString, 69000, 69, 6900, "20250115");
            Sql(connectionString, @"UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate='2025-01-15T13:45:12.123' WHERE rentLicensePaymentID=60000;
UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate='2025-01-31T13:45:12.123' WHERE rentLicensePaymentID IN(61000,62000);");
        }
        AddReceipt(targetConnection, 65000, 65, 906500, "20250115");
        TargetSql(@"UPDATE dbo.RentLicensesPayment SET rentLicPay_VouNo=N'Edited receipt after B4' WHERE rentLicensePaymentID=63000;
UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate='20250116' WHERE rentLicensePaymentID=64000;");
        var before = Snapshot();
        var balancesBefore = LegacyReportBalances();
        var baseline = LegacyLicencePaymentReconciliation.Preview(targetConnection, sourceDatabase, true);
        Check(!baseline.Tables["Plan"].Rows.Cast<DataRow>().Any(r => (int)r["PaymentId"] >= 60000), "uncorrected duplicate months and blocked dependency cycle remain unallocated");
        var package = baseline.Copy();
        DateTime oldDate = (DateTime)package.Tables["TargetPayments"].Rows.Cast<DataRow>().Single(r => (int)r["rentLicensePaymentID"] == 60000)["rentLicPay_ForDate"];
        LegacyLicencePaymentReconciliation.CorrectBillingMonth(package, 60000, 2025, 2);
        Check(package.Tables["BillingDateCorrections"].Rows.Count == 1, "one explicit receipt date correction recorded");
        Check((DateTime)package.Tables["BillingDateCorrections"].Rows[0]["NewForDate"] == oldDate.AddMonths(1), "explicit month change preserves day and exact SQL timestamp");
        var plan = package.Tables["Plan"];
        Check(plan.Rows.Count == baseline.Tables["Plan"].Rows.Count + 3, "one confirmed month resolves duplicate receipt months and complete dependent cycle");
        Check(plan.Columns.Count == 8 && plan.Columns[6].ColumnName == "OldForDate" && plan.Columns[7].ColumnName == "NewForDate", "date plan appends typed old/new billing dates after amount columns");
        var cycle = new Dictionary<int, int> { { 60000,6001 }, { 60001,6000 }, { 60002,6002 } };
        foreach (var item in cycle)
            Check(plan.Rows.Cast<DataRow>().Any(r => (int)r["PaymentId"] == item.Key && (int)r["NewDetailId"] == item.Value), "confirmed date repairs cycle receipt " + item.Key);
        foreach (DataRow row in plan.Rows)
            Check((int)row["PaymentId"] == 60000 ? (DateTime)row["NewForDate"] == oldDate.AddMonths(1) : Object.Equals(row["OldForDate"], row["NewForDate"]),
                "only explicitly confirmed receipt changes billing date: " + row["PaymentId"]);
        Unchanged(before, false, "date correction helper only prepares evidence");

        var leap = LegacyLicencePaymentReconciliation.Preview(targetConnection, sourceDatabase);
        LegacyLicencePaymentReconciliation.CorrectBillingMonth(leap, 61000, 2024, 2);
        var leapRow = leap.Tables["Plan"].Rows.Cast<DataRow>().Single(r => (int)r["PaymentId"] == 61000);
        Check(((DateTime)leapRow["NewForDate"]).Day == 29 && (DateTime)leapRow["NewForDate"] == ((DateTime)leapRow["OldForDate"]).AddMonths(-11), "year correction clamps day 31 to leap February and preserves time");
        Check(leap.Tables["Plan"].Columns.Count == 6 && !leap.Tables["Plan"].Columns.Contains("NewAmount"), "explicit dates also work with legacy receipt amount policy");
        var monthEnd = baseline.Copy();
        LegacyLicencePaymentReconciliation.CorrectBillingMonth(monthEnd, 62000, 2025, 2);
        var monthEndRow = monthEnd.Tables["Plan"].Rows.Cast<DataRow>().Single(r => (int)r["PaymentId"] == 62000);
        Check(((DateTime)monthEndRow["NewForDate"]).Day == 28 && (DateTime)monthEndRow["NewForDate"] == ((DateTime)monthEndRow["OldForDate"]).AddMonths(1), "month-end correction clamps to nonleap February without losing time");
        LegacyLicencePaymentReconciliation.CorrectBillingMonth(package, 62000, 2025, 2);
        Check(package.Tables["BillingDateCorrections"].Rows.Count == 2, "independent explicit corrections can share a reviewed package");

        foreach (int id in new[] { 63000,64000,65000,66000,67000,68000,69000,17000,999999 })
        {
            var blocked = baseline.Copy();
            Rejected(() => LegacyLicencePaymentReconciliation.CorrectBillingMonth(blocked, id, 2025, 2), "explicit correction rejects edited/new/unpaid/duplicate/colliding/unsafe/missing receipt " + id);
            Unchanged(before, false, "blocked explicit date produces no partial database correction");
        }
        var sameMonth = baseline.Copy();
        Rejected(() => LegacyLicencePaymentReconciliation.CorrectBillingMonth(sameMonth, 60000, 2025, 1), "same existing month is not silently treated as a correction");
        var invalidMonth = baseline.Copy();
        Rejected(() => LegacyLicencePaymentReconciliation.CorrectBillingMonth(invalidMonth, 60000, 2025, 13), "invalid calendar month rejected");
        var duplicate = package.Copy();
        duplicate.Tables["BillingDateCorrections"].Rows.Add(60000, oldDate.AddMonths(1));
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, duplicate, false), "duplicate explicit receipt instructions rejected");

        LegacyLicencePaymentReconciliation.SavePackage(package, packageFile);
        package = LegacyLicencePaymentReconciliation.LoadPackage(packageFile);
        Check(package.Tables["BillingDateCorrections"].Columns["NewForDate"].DataType == typeof(DateTime), "saved explicit correction retains date type");
        foreach (string column in new[] { "OldForDate", "NewForDate" })
        {
            var tampered = package.Copy();
            var row = tampered.Tables["Plan"].Rows.Cast<DataRow>().Single(r => (int)r["PaymentId"] == 60000);
            row[column] = ((DateTime)row[column]).AddDays(1);
            Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, tampered, false), "tampered plan billing evidence rejected: " + column);
            Unchanged(before, false, "billing evidence rejection preserves both databases");
        }
        var changedCorrection = package.Copy();
        changedCorrection.Tables["BillingDateCorrections"].Rows[0]["NewForDate"] = oldDate.AddMonths(1).AddDays(1);
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, changedCorrection, false), "tampered explicit correction metadata rejected against stored plan");
        var missingCorrection = package.Copy();
        missingCorrection.Tables.Remove("BillingDateCorrections");
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, missingCorrection, false), "date plan without explicit instruction rejected");
        var blockedPartial = package.Copy();
        blockedPartial.Tables["BillingDateCorrections"].Rows.Add(67000, new DateTime(2025,2,15));
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, blockedPartial, false), "one blocked explicit date rejects complete package instead of applying other corrections");
        Unchanged(before, false, "malformed or partly blocked correction package performs no writes");

        SourceSql("UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate=DATEADD(day,1,rentLicPay_ForDate) WHERE rentLicensePaymentID=60000;");
        var drift = Snapshot();
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "source receipt billing date drift rejected");
        Unchanged(drift, false, "source billing date drift preserved");
        SourceSql("UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate=DATEADD(day,-1,rentLicPay_ForDate) WHERE rentLicensePaymentID=60000;");
        TargetSql("UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate=DATEADD(day,1,rentLicPay_ForDate) WHERE rentLicensePaymentID=60000;");
        drift = Snapshot();
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "target receipt billing date drift rejected");
        Unchanged(drift, false, "target billing date drift preserved");
        TargetSql("UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate=DATEADD(day,-1,rentLicPay_ForDate) WHERE rentLicensePaymentID=60000;");
        TargetSql("ALTER TABLE dbo.RentLicensesPayment WITH CHECK ADD CONSTRAINT CK_TestRejectCorrectedBillingDate CHECK (rentLicensePaymentID<>60000 OR MONTH(rentLicPay_ForDate)<>2);");
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "billing date constraint aborts combined link amount and date update");
        Unchanged(before, false, "date constraint failure rolls back every correction field");
        TargetSql("ALTER TABLE dbo.RentLicensesPayment DROP CONSTRAINT CK_TestRejectCorrectedBillingDate;");

        LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false);
        VerifyExactPackageResult(package, "explicit billing date apply");
        var balancesAfter = LegacyReportBalances();
        foreach (var balance in balancesBefore)
            Check(balancesAfter[balance.Key] <= balance.Value, "date correction cannot increase report balance " + balance.Key);
        var applied = Snapshot();
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "explicit date package replay rejected");
        Unchanged(applied, false, "explicit date replay preserves corrected values");
        TargetSql("UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate=DATEADD(day,1,rentLicPay_ForDate) WHERE rentLicensePaymentID=60000;");
        drift = Snapshot();
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, true), "date rollback refuses to overwrite later billing date edit");
        Unchanged(drift, false, "later billing date edit remains untouched");
        TargetSql("UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate=DATEADD(day,-1,rentLicPay_ForDate) WHERE rentLicensePaymentID=60000;");
        LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, true);
        Unchanged(before, false, "date rollback restores original billing timestamps amounts and links exactly");
        LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, leap, false);
        VerifyExactPackageResult(leap, "receipt policy leap-year billing date apply");
        Check(Object.Equals(Sql(targetConnection, "SELECT rentLicPay_ForDate FROM dbo.RentLicensesPayment WHERE rentLicensePaymentID=61000"), leapRow["NewForDate"]), "leap-year timestamp written without truncating SQL datetime precision");
        LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, leap, true);
        Unchanged(before, false, "receipt-policy date rollback leaves every original value intact");
        Console.WriteLine("PASS: explicit billing month, duplicate resolution and dependent cycle, date precision, frozen records, tampering, atomic failure and rollback");
    }

    private static void VerifyCalendarMonths(string packageFile)
    {
        foreach (string connectionString in new[] { Connection(sourceDatabase), targetConnection })
        {
            for (int id = 80; id <= 109; id++)
            {
                if (id == 106 && connectionString != targetConnection) continue;
                bool hasReceipts = id != 98 && id != 99 && id != 100 && id != 104 && id != 105 && id != 106 && id != 107 && id != 108 && id != 109;
                AddRental(connectionString, id);
                AddDetail(connectionString, id * 100 + 1, id, "20250815", hasReceipts);
                AddDetail(connectionString, id * 100 + 2, id, "20250915", hasReceipts);
                Sql(connectionString, "UPDATE dbo.RentLicensesDetails SET rd_mNo=rentLicencesDetailsID-@base WHERE rentLicenseID=@rental;", new SqlParameter("@base",id*100),new SqlParameter("@rental",id));
                if (hasReceipts)
                {
                    AddReceipt(connectionString, id * 1000 + 1, id, id * 100 + 1, "20250915");
                    AddReceipt(connectionString, id * 1000 + 2, id, id * 100 + 2, "20251015");
                }
            }
            AddDetail(connectionString, 8003, 80, "20251015", false);
            AddDetail(connectionString, 8004, 80, "20251115", false);
            AddReceipt(connectionString, 88003, 88, 8801, "20251115");
            Sql(connectionString, @"UPDATE dbo.RentLicensesDetails SET rd_mNo=3 WHERE rentLicencesDetailsID=8003;
UPDATE dbo.RentLicensesDetails SET rd_mNo=4 WHERE rentLicencesDetailsID=8004;
UPDATE dbo.RentLicensesDetails SET rd_amount=45 WHERE rentLicencesDetailsID=8002;
UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate='20251115',rentLicencesDetailsID=8002,rentLicPay_Amount=45 WHERE rentLicensePaymentID=80001;
UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate='20250915',rentLicencesDetailsID=8001 WHERE rentLicensePaymentID=80002;
DELETE dbo.RentLicensesPayment WHERE rentLicensePaymentID IN(81002,82002,83002);
UPDATE dbo.RentLicensesDetails SET rd_isPaid=0 WHERE rentLicencesDetailsID IN(8102,8202,8302);
UPDATE dbo.RentLicensesDetails SET rd_fromDate='20250801',rd_toDate='20250831' WHERE rentLicencesDetailsID=8101;
UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate='20250815' WHERE rentLicensePaymentID=81001;
UPDATE dbo.RentLicensesDetails SET rd_fromDate='20240115',rd_toDate='20240214' WHERE rentLicencesDetailsID=8201;
UPDATE dbo.RentLicensesDetails SET rd_fromDate='20240215',rd_toDate='20240314' WHERE rentLicencesDetailsID=8202;
UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate='20240215' WHERE rentLicensePaymentID=82001;
UPDATE dbo.RentLicensesDetails SET rd_fromDate='20251115',rd_toDate='20251214' WHERE rentLicencesDetailsID=8301;
UPDATE dbo.RentLicensesDetails SET rd_fromDate='20251215',rd_toDate='20260114' WHERE rentLicencesDetailsID=8302;
UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate='20251215' WHERE rentLicensePaymentID=83001;
UPDATE dbo.RentLicensesDetails SET rd_mNo=1 WHERE rentLicencesDetailsID=8402;
UPDATE dbo.RentLicensesDetails SET rd_mNo=3 WHERE rentLicencesDetailsID=8502;
UPDATE dbo.RentLicensesDetails SET rd_fromDate='20250820',rd_toDate='20250919' WHERE rentLicencesDetailsID=8602;
UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate='20250920' WHERE rentLicensePaymentID=87002;
UPDATE dbo.RentLicensesDetails SET rd_isPaid=0 WHERE rentLicencesDetailsID=8901;
UPDATE dbo.RentLicensesPayment SET rentLicPay_Amount=45 WHERE rentLicensePaymentID=90001;
UPDATE dbo.RentLicensesPayment SET rentLicencesDetailsID=9102 WHERE rentLicensePaymentID=91001;
UPDATE dbo.RentLicensesPayment SET rentLicencesDetailsID=9101 WHERE rentLicensePaymentID=91002;
UPDATE dbo.RentLicensesDetails SET rd_fromDate='20250801',rd_toDate='20250831' WHERE rentLicencesDetailsID=9201;
UPDATE dbo.RentLicensesDetails SET rd_toDate='20250814' WHERE rentLicencesDetailsID=9301;
UPDATE dbo.RentLicensesDetails SET rd_toDate='20251015' WHERE rentLicencesDetailsID=9401;
UPDATE dbo.RentLicensesDetails SET rd_toDate=NULL WHERE rentLicencesDetailsID=9501;
UPDATE dbo.RentLicensesDetails SET rd_amount=0 WHERE rentLicencesDetailsID=9601;
UPDATE dbo.RentLicensesPayment SET rentLicPay_Amount=0 WHERE rentLicensePaymentID=97001;
UPDATE dbo.RentLicensesDetails SET rd_isPaid=1 WHERE rentLicencesDetailsID=9901;
UPDATE dbo.RentLicensesDetails SET rd_mNo=NULL WHERE rentLicencesDetailsID=10301;
UPDATE dbo.RentLicensesDetails SET rd_fromDate='20250801',rd_toDate='20250831' WHERE rentLicencesDetailsID=10401;
UPDATE dbo.RentLicensesDetails SET rd_fromDate='20250901',rd_toDate='20250930' WHERE rentLicencesDetailsID=10402;
UPDATE dbo.RentLicensesDetails SET rd_fromDate='20251015',rd_toDate='20251114' WHERE rentLicencesDetailsID=10502;
UPDATE dbo.RentLicensesDetails SET rd_amount=0 WHERE rentLicenseID=107;
UPDATE dbo.RentLicensesDetails SET rd_amount=NULL WHERE rentLicencesDetailsID=10801;
UPDATE dbo.RentLicensesDetails SET rd_amount=-40 WHERE rentLicencesDetailsID=10901;");
        }
        AddReceipt(targetConnection, 100001, 100, 10001, "20250915");
        TargetSql(@"UPDATE dbo.RentLicensesDetails SET rd_isPaid=1,edited_Date='20261013',CustomNote=N'Current client paid flag' WHERE rentLicencesDetailsID=10001;
UPDATE dbo.RentLicensesPayment SET rentLicPay_VouNo=N'Current client receipt edit',edited_Date='20261013' WHERE rentLicensePaymentID=101001;
UPDATE dbo.RentLicensesDetails SET edited_Date='20261013',CustomNote=N'Current client schedule audit' WHERE rentLicencesDetailsID=10201;");
        var before = Snapshot();
        var balancesBefore = LegacyReportBalances();
        var original = LegacyLicencePaymentReconciliation.Preview(targetConnection, sourceDatabase, true);
        Check(!original.Tables.Contains("DetailDatePlan") && !original.Tables["Meta"].Columns.Contains("MonthPolicy"), "old preview retains old package structure");
        var keep = original.Copy();
        LegacyLicencePaymentReconciliation.EnableCalendarMonths(keep);
        Check(Convert.ToString(keep.Tables["Meta"].Rows[0]["UnreceiptedMonthPolicy"]) == "Keep", "single-argument calendar option keeps rentals without receipts unchanged");
        Check(keep.Tables["Plan"].Rows.Count == 0, "calendar phase has no receipt corrections");
        foreach (int id in new[] {9801,9802,10501,10502,10601,10602,10701,10702})
            Check(!keep.Tables["DetailDatePlan"].Rows.Cast<DataRow>().Any(r => (int)r["DetailId"] == id), "no-receipt rental is untouched without explicit start-month policy " + id);
        var package = original.Copy();
        LegacyLicencePaymentReconciliation.EnableCalendarMonths(package, true);
        Check(Convert.ToString(package.Tables["Meta"].Rows[0]["MonthPolicy"]) == "CalendarMonth" && Convert.ToString(package.Tables["Meta"].Rows[0]["UnreceiptedMonthPolicy"]) == "StartMonth", "both calendar and unreceipted start-month policies persisted");
        Check(package.Tables["Plan"].Rows.Count == 0, "calendar plan never changes receipt links, amounts, or dates");
        Check(package.Tables["DetailDatePlan"].Columns.Count == 8, "date plan has complete original/new dates and rental/receipt/basis evidence");
        var dates = package.Tables["DetailDatePlan"].Rows.Cast<DataRow>().ToDictionary(r => (int)r["DetailId"]);
        var expected = new Dictionary<int, DateTime> {
            {8001,new DateTime(2025,9,1)}, {8002,new DateTime(2025,11,1)}, {8003,new DateTime(2025,12,1)}, {8004,new DateTime(2026,1,1)},
            {8102,new DateTime(2025,9,1)}, {8201,new DateTime(2024,2,1)}, {8202,new DateTime(2024,3,1)},
            {8301,new DateTime(2025,12,1)}, {8302,new DateTime(2026,1,1)},
            {9801,new DateTime(2025,8,1)}, {9802,new DateTime(2025,9,1)},
            {10001,new DateTime(2025,9,1)}, {10002,new DateTime(2025,10,1)},
            {10101,new DateTime(2025,9,1)}, {10102,new DateTime(2025,10,1)},
            {10201,new DateTime(2025,9,1)}, {10202,new DateTime(2025,10,1)},
            {10501,new DateTime(2025,8,1)}, {10502,new DateTime(2025,10,1)},
            {10601,new DateTime(2025,8,1)}, {10602,new DateTime(2025,9,1)},
            {10701,new DateTime(2025,8,1)}, {10702,new DateTime(2025,9,1)}
        };
        Check(dates.Count == expected.Count, "only independently supported rental sequences and approved unreceipted months are normalized");
        foreach (var item in expected)
        {
            Check(dates.ContainsKey(item.Key) && (DateTime)dates[item.Key]["NewFromDate"] == item.Value, "receipt sequence or explicit start month selects correct month " + item.Key);
            Check((DateTime)dates[item.Key]["NewToDate"] == item.Value.AddMonths(1).AddDays(-1), "calendar end preserves leap/year boundary " + item.Key);
            Check((int)dates[item.Key]["RentalId"] == item.Key / 100 && !String.IsNullOrWhiteSpace(Convert.ToString(dates[item.Key]["Basis"])), "review evidence identifies rental and month basis " + item.Key);
        }
        Check((int)dates[8001]["PaymentId"] == 80002 && (int)dates[8002]["PaymentId"] == 80001, "billing month order, not receipt ID order, anchors independently ordered installments");
        Check(dates[8003].IsNull("PaymentId") && dates[8004].IsNull("PaymentId") && dates[9801].IsNull("PaymentId"), "unpaid future and no-receipt dates do not invent payment IDs");
        Check(!dates.ContainsKey(8101), "already canonical and matching paid month remains untouched");
        foreach (int rental in new[] {84,85,86,87,88,89,90,91,92,93,94,95,96,97,99,103,104,108,109})
            Check(!dates.Values.Any(r => (int)r["RentalId"] == rental), "whole rental skipped for ambiguity, conflict, invalid data or no required changes " + rental);
        Check(dates.ContainsKey(10001) && dates.ContainsKey(10101) && dates.ContainsKey(10201), "current new receipts and client edits remain valid evidence without B4 row equality");
        Unchanged(before, false, "calendar phase preview makes no database changes");
        var mixed = package.Copy();
        Rejected(() => LegacyLicencePaymentReconciliation.CorrectBillingMonth(mixed, 60000, 2025, 2), "calendar phase rejects explicit receipt date corrections");
        mixed = original.Copy();
        LegacyLicencePaymentReconciliation.CorrectBillingMonth(mixed, 60000, 2025, 2);
        Rejected(() => LegacyLicencePaymentReconciliation.EnableCalendarMonths(mixed, true), "existing explicit receipt correction cannot be mixed into date-only phase");
        LegacyLicencePaymentReconciliation.SavePackage(package, packageFile);
        package = LegacyLicencePaymentReconciliation.LoadPackage(packageFile);
        Check(package.Tables["DetailDatePlan"].Columns["NewFromDate"].DataType == typeof(DateTime), "saved calendar package preserves typed dates");
        foreach (string column in new[] {"OldFromDate","OldToDate","NewFromDate","NewToDate"})
        {
            var tampered = package.Copy();
            tampered.Tables["DetailDatePlan"].Rows[0][column] = ((DateTime)tampered.Tables["DetailDatePlan"].Rows[0][column]).AddDays(1);
            Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, tampered, false), "calendar date evidence tamper rejected " + column);
            Unchanged(before, false, "calendar evidence rejection preserves all current data");
        }
        foreach (string column in new[] {"MonthPolicy","UnreceiptedMonthPolicy"})
        {
            var tampered = package.Copy(); tampered.Tables["Meta"].Rows[0][column] = "Unknown";
            Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, tampered, false), "unknown calendar policy rejected " + column);
        }
        var changedPolicy = package.Copy(); changedPolicy.Tables["Meta"].Rows[0]["UnreceiptedMonthPolicy"] = "Keep";
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, changedPolicy, false), "start-month policy cannot be removed without changing reviewed evidence");
        var missingPolicy = package.Copy(); missingPolicy.Tables["Meta"].Columns.Remove("MonthPolicy");
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, missingPolicy, false), "calendar package cannot masquerade as old cutoff package");
        var missingDates = package.Copy(); missingDates.Tables.Remove("DetailDatePlan");
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, missingDates, false), "calendar package requires its reviewed date plan");
        var missingRow = package.Copy(); missingRow.Tables["DetailDatePlan"].Rows.RemoveAt(0);
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, missingRow, false), "calendar package cannot omit one reviewed row");
        Unchanged(before, false, "calendar package tampering never partially applies");
        SourceSql("UPDATE dbo.RentLicensesDetails SET rd_toDate=DATEADD(day,1,rd_toDate) WHERE rentLicencesDetailsID=8001;");
        var drift = Snapshot();
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "B4 snapshot drift rejects calendar execution");
        Unchanged(drift, false, "B4 snapshot drift remains untouched");
        SourceSql("UPDATE dbo.RentLicensesDetails SET rd_toDate=DATEADD(day,-1,rd_toDate) WHERE rentLicencesDetailsID=8001;");
        TargetSql("UPDATE dbo.RentLicensesPayment SET rentLicPay_VouNo=N'Edited since preview' WHERE rentLicensePaymentID=80002;");
        drift = Snapshot();
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "current receipt edit since preview rejects calendar execution");
        Unchanged(drift, false, "later client receipt edit remains untouched");
        TargetSql("UPDATE dbo.RentLicensesPayment SET rentLicPay_VouNo=N'TEST-80002' WHERE rentLicensePaymentID=80002;");
        TargetSql(@"CREATE TRIGGER RejectCalendarDateUpdate ON dbo.RentLicensesDetails AFTER UPDATE AS
BEGIN RAISERROR('TEST: installment trigger',16,1); ROLLBACK TRANSACTION; END;");
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "enabled installment trigger blocks date phase safely");
        Unchanged(before, false, "installment trigger guard preserves all current rows");
        TargetSql("DROP TRIGGER dbo.RejectCalendarDateUpdate;");
        TargetSql("ALTER TABLE dbo.RentLicensesDetails WITH CHECK ADD CONSTRAINT CK_TestCalendarStart CHECK (rentLicencesDetailsID<>8001 OR DAY(rd_fromDate)<>1);");
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "constraint aborts calendar date write transaction");
        Unchanged(before, false, "constraint failure rolls back every calendar correction");
        TargetSql("ALTER TABLE dbo.RentLicensesDetails DROP CONSTRAINT CK_TestCalendarStart;");
        TargetSql(@"CREATE TRIGGER RejectAnyReceiptUpdateDuringCalendar ON dbo.RentLicensesPayment AFTER UPDATE AS
BEGIN RAISERROR('TEST: calendar phase must never issue a receipt UPDATE, even for zero rows',16,1); ROLLBACK TRANSACTION; END;");
        LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false);
        Check(true, "calendar apply succeeds with receipt UPDATE forbidden by trigger");
        VerifyExactPackageResult(package, "calendar sequence phase changes only approved detail from/to dates");
        Check(Rows(targetConnection,"RentLicensesPayment",false) == before["TargetRentLicensesPayment"], "every current receipt including new and edited data remains exactly unchanged");
        Check(Convert.ToInt32(Sql(targetConnection,"SELECT COUNT(*) FROM dbo.RentLicensesDetails WHERE rentLicenseID=107 AND rd_amount=0 AND rd_isPaid=0")) == 2, "unreceipted zero-charge installments retain zero amounts and unpaid flags");
        Check(Convert.ToDateTime(Sql(targetConnection,"SELECT rd_fromDate FROM dbo.RentLicensesDetails WHERE rentLicencesDetailsID=8001")) == new DateTime(2025,9,1)
            && Convert.ToDateTime(Sql(targetConnection,"SELECT rd_toDate FROM dbo.RentLicensesDetails WHERE rentLicencesDetailsID=8001")) == new DateTime(2025,9,30), "independent receipt sequence selects September without using old August from-month");
        var balancesAfter = LegacyReportBalances();
        foreach (var balance in balancesBefore) Check(balancesAfter[balance.Key] == balance.Value, "date-only phase preserves exact financial balance " + balance.Key);
        var applied = Snapshot();
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "calendar package replay rejected");
        Unchanged(applied, false, "calendar replay preserves corrected values");
        var clean = LegacyLicencePaymentReconciliation.Preview(targetConnection, sourceDatabase, true);
        LegacyLicencePaymentReconciliation.EnableCalendarMonths(clean,true);
        Check(clean.Tables["Plan"].Rows.Count == 0 && clean.Tables["DetailDatePlan"].Rows.Count == 0, "fresh calendar preview proposes no repeated normalization");
        TargetSql("UPDATE dbo.RentLicensesDetails SET rd_toDate=DATEADD(day,1,rd_toDate) WHERE rentLicencesDetailsID=8001;");
        drift = Snapshot();
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, true), "calendar rollback refuses later schedule edit");
        Unchanged(drift, false, "later schedule edit survives rollback conflict");
        TargetSql("UPDATE dbo.RentLicensesDetails SET rd_toDate=DATEADD(day,-1,rd_toDate) WHERE rentLicencesDetailsID=8001;");
        LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, true);
        Check(true, "calendar rollback also issues no receipt UPDATE");
        Unchanged(before, false, "calendar rollback restores every original date and preserves all client financial data");
        TargetSql("DROP TRIGGER dbo.RejectAnyReceiptUpdateDuringCalendar;");
        Console.WriteLine("PASS: independently ordered receipt months, whole-rental validation, unpaid future months, explicit no-receipt start months, current client data, date-only atomicity and rollback");
    }

    private static void VerifyContractReconstruction(string packageFile)
    {
        foreach (string connectionString in new[] { Connection(sourceDatabase), targetConnection })
        {
            AddRental(connectionString, 120);
            Sql(connectionString, "UPDATE dbo.RentLicenses SET rentLicense_from='20240101',rentLicense_to='20240731',rentLicense_noOfMonths=7 WHERE rentLicenseID=120;");
            for (int month = 1; month <= 7; month++)
            {
                AddDetail(connectionString, 12000 + month, 120, new DateTime(2024,month,1).ToString("yyyyMMdd"), month <= 5);
                if (month <= 5) AddReceipt(connectionString, 120000 + month, 120, new[] {12002,12005,12004,12001,12003}[month-1], new DateTime(2024,month,15).ToString("yyyyMMdd"));
            }
            Sql(connectionString, "UPDATE dbo.RentLicensesDetails SET rd_fromDate=DATEADD(month,3,rd_fromDate),rd_toDate=EOMONTH(DATEADD(month,3,rd_fromDate)) WHERE rentLicenseID=120 AND rd_mNo<=4;");
        }
        var before = Snapshot(); var balancesBefore = LegacyReportBalances();
        var original = LegacyLicencePaymentReconciliation.Preview(targetConnection, sourceDatabase);
        var package = original.Copy();
        LegacyLicencePaymentReconciliation.EnableContractMonthRepair(package,120);
        Check(package.Tables["Plan"].Rows.Count == 5 && package.Tables["DetailDatePlan"].Rows.Count == 4, "contract/ForDate evidence reconstructs four dates and a five-link cycle");
        for (int i=1;i<=5;i++)
        {
            var row=package.Tables["Plan"].Rows.Cast<DataRow>().Single(r=>(int)r["PaymentId"]==120000+i);
            Check((int)row["NewDetailId"]==12000+i, "contract ordinal and ForDate independently choose receipt destination "+i);
        }
        Check((DateTime)package.Tables["DetailDatePlan"].Rows.Cast<DataRow>().Single(r=>(int)r["DetailId"]==12002)["NewToDate"]==new DateTime(2024,2,29), "contract reconstruction preserves leap-year end");
        Action<DataSet>[] conflicts = {
            s => s.Tables["TargetPayments"].Rows.Cast<DataRow>().Single(r=>(int)r["rentLicensePaymentID"]==120001)["rentLicPay_ForDate"]=new DateTime(2024,2,15),
            s => s.Tables["TargetPayments"].Rows.Cast<DataRow>().Single(r=>(int)r["rentLicensePaymentID"]==120001)["rentLicPay_ForDate"]=DBNull.Value,
            s => s.Tables["TargetPayments"].Rows.Cast<DataRow>().Single(r=>(int)r["rentLicensePaymentID"]==120001)["rentLicPay_ForDate"]=new DateTime(2023,12,15),
            s => s.Tables["TargetPayments"].Rows.Cast<DataRow>().Single(r=>(int)r["rentLicensePaymentID"]==120001)["rentLicPay_Amount"]=41f,
            s => s.Tables["TargetPayments"].Rows.Remove(s.Tables["TargetPayments"].Rows.Cast<DataRow>().Single(r=>(int)r["rentLicensePaymentID"]==120001)),
            s => s.Tables["TargetDetails"].Rows.Cast<DataRow>().Single(r=>(int)r["rentLicencesDetailsID"]==12001)["rd_mNo"]=2,
            s => s.Tables["TargetDetails"].Rows.Cast<DataRow>().Single(r=>(int)r["rentLicencesDetailsID"]==12001)["rd_isPaid"]=false,
            s => s.Tables["TargetDetails"].Rows.Cast<DataRow>().Single(r=>(int)r["rentLicencesDetailsID"]==12006)["rd_isPaid"]=true,
            s => s.Tables["TargetDetails"].Rows.Cast<DataRow>().Single(r=>(int)r["rentLicencesDetailsID"]==12001)["rd_amount"]=0f,
            s => s.Tables["TargetDetails"].Rows.Cast<DataRow>().Single(r=>(int)r["rentLicencesDetailsID"]==12001)["rd_fromDate"]=new DateTime(2024,4,2),
            s => s.Tables["TargetDetails"].Rows.Cast<DataRow>().Single(r=>(int)r["rentLicencesDetailsID"]==12001)["CustomNote"]="Client schedule edit",
            s => s.Tables["TargetPayments"].Rows.Cast<DataRow>().Single(r=>(int)r["rentLicensePaymentID"]==120001)["CustomNote"]="Client receipt edit",
            s => s.Tables["TargetRentals"].Rows.Cast<DataRow>().Single(r=>(int)r["rentLicenseID"]==120)["customerID"]=99,
            s => { foreach(string prefix in new[]{"Source","Target"}) s.Tables[prefix+"Rentals"].Rows.Cast<DataRow>().Single(r=>(int)r["rentLicenseID"]==120)["rentLicense_to"]=new DateTime(2024,8,31); },
            s => { foreach(string prefix in new[]{"Source","Target"}) s.Tables[prefix+"Rentals"].Rows.Cast<DataRow>().Single(r=>(int)r["rentLicenseID"]==120)["rentLicense_from"]=new DateTime(2024,1,2); },
            s => s.Tables["TargetPayments"].Rows.Cast<DataRow>().First(r=>(int)r["rentLicenseID"]!=120)["rentLicencesDetailsID"]=12001
        };
        foreach(var conflict in conflicts)
        {
            var invalid=original.Copy(); conflict(invalid);
            Rejected(()=>LegacyLicencePaymentReconciliation.EnableContractMonthRepair(invalid,120),"ambiguous, inconsistent or client-edited contract reconstruction rejected");
        }
        var amountPolicy=LegacyLicencePaymentReconciliation.Preview(targetConnection,sourceDatabase,true);
        Rejected(()=>LegacyLicencePaymentReconciliation.EnableContractMonthRepair(amountPolicy,120),"contract mode cannot change receipt amounts");
        var tampered=package.Copy(); tampered.Tables["DetailDatePlan"].Rows[0]["NewFromDate"]=new DateTime(2024,8,1);
        Rejected(()=>LegacyLicencePaymentReconciliation.Apply(targetConnection,sourceDatabase,tampered,false),"contract date-plan tampering rejected");
        tampered=package.Copy();tampered.Tables["Plan"].Rows.RemoveAt(0);
        Rejected(()=>LegacyLicencePaymentReconciliation.Apply(targetConnection,sourceDatabase,tampered,false),"partial link cycle rejected");
        LegacyLicencePaymentReconciliation.SavePackage(package,packageFile);
        package=LegacyLicencePaymentReconciliation.LoadPackage(packageFile);
        Unchanged(before,false,"contract preview and invalid plans do not write data");
        TargetSql("ALTER TABLE dbo.RentLicensesPayment WITH CHECK ADD CONSTRAINT CK_TestContractReceipt CHECK(rentLicensePaymentID<>120001 OR rentLicencesDetailsID<>12001);");
        Rejected(()=>LegacyLicencePaymentReconciliation.Apply(targetConnection,sourceDatabase,package,false),"receipt constraint fails after dates update");
        Unchanged(before,false,"failed receipt cycle rolls back every date change too");
        TargetSql("ALTER TABLE dbo.RentLicensesPayment DROP CONSTRAINT CK_TestContractReceipt;");
        TargetSql("UPDATE dbo.RentLicensesPayment SET CustomNote=N'Later client edit' WHERE rentLicensePaymentID=120001;");
        var drift=Snapshot();
        Rejected(()=>LegacyLicencePaymentReconciliation.Apply(targetConnection,sourceDatabase,package,false),"contract package rejects client drift");
        Unchanged(drift,false,"later client edit preserved");
        TargetSql("UPDATE dbo.RentLicensesPayment SET CustomNote=N'Keep receipt' WHERE rentLicensePaymentID=120001;");
        LegacyLicencePaymentReconciliation.Apply(targetConnection,sourceDatabase,package,false);
        VerifyExactPackageResult(package,"contract reconstruction changes only approved four dates and five links");
        var afterBalances=LegacyReportBalances();
        foreach(var b in balancesBefore) Check(afterBalances[b.Key]==b.Value,"contract reconstruction preserves each receipt-based balance "+b.Key);
        Check(Convert.ToInt32(Sql(targetConnection,"SELECT COUNT(*) FROM dbo.RentLicensesDetails WHERE rentLicenseID=120 AND rd_isPaid=1"))==5,"contract repair preserves paid flags");
        var clean=LegacyLicencePaymentReconciliation.Preview(targetConnection,sourceDatabase);
        LegacyLicencePaymentReconciliation.EnableContractMonthRepair(clean,120);
        Check(clean.Tables["Plan"].Rows.Count==0 && clean.Tables["DetailDatePlan"].Rows.Count==0,"completed contract repair has no repeated changes");
        Rejected(()=>LegacyLicencePaymentReconciliation.Apply(targetConnection,sourceDatabase,package,false),"contract package cannot replay");
        LegacyLicencePaymentReconciliation.Apply(targetConnection,sourceDatabase,package,true);
        Unchanged(before,false,"contract rollback restores all six original tables exactly");
        Console.WriteLine("PASS: contract dates plus ordinals and unique receipt months, link cycle, full paid coverage, client guards, atomic rollback and exact restoration");
    }

    private static DataRow SequenceRow(DataSet snapshot, string table, int id)
    {
        string key = table.EndsWith("Payments", StringComparison.Ordinal) ? "rentLicensePaymentID"
            : table.EndsWith("Details", StringComparison.Ordinal) ? "rentLicencesDetailsID" : "rentLicenseID";
        return snapshot.Tables[table].Rows.Cast<DataRow>().Single(r => (int)r[key] == id);
    }

    private static void VerifyReceiptSequence(string packageFile)
    {
        foreach (string connectionString in new[] { Connection(sourceDatabase), targetConnection })
        {
            AddRental(connectionString, 140);
            AddRental(connectionString, 141);
            Sql(connectionString, "UPDATE dbo.RentLicenses SET rentLicense_from='20231201',rentLicense_to='20241031',rentLicense_noOfMonths=11 WHERE rentLicenseID=140;");
            AddDetail(connectionString, 13999, 140, "20231201", true);
            AddReceipt(connectionString, 140000, 140, 13999, "20231215");
            for (int month = 1; month <= 10; month++)
                AddDetail(connectionString, 14000 + month, 140, new DateTime(2024, month, 1).ToString("yyyyMMdd"), month <= 6);
            int?[] oldLinks = { 14002, 14003, 14001, 14004, 14005, 14006, 14101, null };
            for (int index = 1; index <= 8; index++)
                AddReceipt(connectionString, 140000 + index, 140, oldLinks[index - 1], "20240115");
            AddDetail(connectionString, 14101, 141, "20240101", true);
            AddDetail(connectionString, 14102, 141, "20240201", false);
            AddReceipt(connectionString, 141001, 141, 14101, "20240115");
            Sql(connectionString, @"UPDATE dbo.RentLicensesPayment SET rentLicPay_PaymentDate='20240201',added_Date='20190102' WHERE rentLicenseID=140;
UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate='2024-01-31T13:45:12.123' WHERE rentLicensePaymentID IN(140001,140002,140005);
UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate='2024-01-10T07:15:00',rentLicPay_PaymentDate='20240501' WHERE rentLicensePaymentID=140003;
UPDATE dbo.RentLicensesPayment SET rentLicPay_PaymentDate='20240301' WHERE rentLicensePaymentID=140002;
UPDATE dbo.RentLicensesPayment SET rentLicPay_PaymentDate='20240401' WHERE rentLicensePaymentID=140005;
UPDATE dbo.RentLicensesPayment SET rentLicPay_ForDate='20240112' WHERE rentLicensePaymentID=140006;
UPDATE dbo.RentLicensesPayment SET added_Date='20190101' WHERE rentLicensePaymentID=140004;");
        }
        var before = Snapshot(); var balancesBefore = LegacyReportBalances();
        var original = LegacyLicencePaymentReconciliation.Preview(targetConnection, sourceDatabase);
        var package = original.Copy(); var firstMonth = new DateTime(2024, 1, 1);
        int[] anchors = { 140003, 140001 };
        int[] order = { 140003, 140001, 140006, 140004, 140007, 140008, 140002, 140005 };
        LegacyLicencePaymentReconciliation.EnableReceiptSequenceRepair(package, 140, firstMonth, anchors);
        Check(package.Tables["Plan"].Rows.Count == 8, "sequence includes every selected receipt, including an unchanged anchor");
        Check(package.Tables["Plan"].Columns.Count == 6 && !package.Tables["Plan"].Columns.Contains("NewAmount"), "sequence may change only receipt link and billing date");
        Check(!package.Tables.Contains("DetailDatePlan"), "sequence never changes installment dates");
        Check(package.Tables["PaidFlagPlan"].Rows.Count == 2, "only two newly covered unpaid installments become paid");
        Check((string)package.Tables["Meta"].Rows[0]["SequenceFirstPaymentIds"] == "140003,140001", "reviewed anchor order is retained");
        for (int index = 0; index < order.Length; index++)
        {
            DataRow change = package.Tables["Plan"].Rows.Cast<DataRow>().Single(r => (int)r["PaymentId"] == order[index]);
            var old = SequenceRow(original, "TargetPayments", order[index]);
            Check((int)change["NewDetailId"] == 14001 + index, "anchors and cash date/billing date/added date/ID tie breakers select installment " + index);
            Check(Object.Equals(change["OldDetailId"], old["rentLicencesDetailsID"]), "sequence preserves original null or stale link evidence " + order[index]);
            Check((DateTime)change["NewForDate"] == ((DateTime)old["rentLicPay_ForDate"]).AddMonths(index), "sequence preserves original day and exact time with month-end clamping " + order[index]);
        }
        DateTime leapDate = (DateTime)package.Tables["Plan"].Rows.Cast<DataRow>().Single(r => (int)r["PaymentId"] == 140001)["NewForDate"];
        Check(leapDate.Day == 29 && leapDate.TimeOfDay == ((DateTime)SequenceRow(original, "TargetPayments", 140001)["rentLicPay_ForDate"]).TimeOfDay,
            "January 31 sequence preserves time in leap February");
        foreach (DataRow change in package.Tables["PaidFlagPlan"].Rows)
            Check(((int)change["DetailId"] == 14007 || (int)change["DetailId"] == 14008) && !(bool)change["OldIsPaid"] && (bool)change["NewIsPaid"]
                && (int)change["RentalId"] == 140 && (int)change["PaymentId"] == order[(int)change["DetailId"] - 14001], "paid-state evidence is limited to exact assigned installments");

        Action<DataSet, string, int, string, object> both = (s, table, id, column, value) => {
            foreach (string prefix in new[] { "Source", "Target" }) SequenceRow(s, prefix + table, id)[column] = value;
        };
        var conflicts = new Dictionary<string, Action<DataSet>> {
            { "edited client receipt", s => SequenceRow(s,"TargetPayments",140002)["CustomNote"]="Later receipt edit" },
            { "edited client destination", s => SequenceRow(s,"TargetDetails",14007)["CustomNote"]="Later schedule edit" },
            { "new receipt absent from B4", s => s.Tables["SourcePayments"].Rows.Remove(SequenceRow(s,"SourcePayments",140002)) },
            { "new installment absent from B4", s => s.Tables["SourceDetails"].Rows.Remove(SequenceRow(s,"SourceDetails",14007)) },
            { "changed rental identity", s => SequenceRow(s,"TargetRentals",140)["customerID"]=99 },
            { "edited covering contract start", s => SequenceRow(s,"TargetRentals",140)["rentLicense_from"]=new DateTime(2023,11,1) },
            { "edited covering contract end", s => SequenceRow(s,"TargetRentals",140)["rentLicense_to"]=new DateTime(2024,11,30) },
            { "missing contract start", s => both(s,"Rentals",140,"rentLicense_from",DBNull.Value) },
            { "missing contract end", s => both(s,"Rentals",140,"rentLicense_to",DBNull.Value) },
            { "reversed contract bounds", s => both(s,"Rentals",140,"rentLicense_from",new DateTime(2024,11,1)) },
            { "sequence before contract start month", s => both(s,"Rentals",140,"rentLicense_from",new DateTime(2024,2,1)) },
            { "sequence after contract end month", s => both(s,"Rentals",140,"rentLicense_to",new DateTime(2024,7,31)) },
            { "missing selected billing date", s => both(s,"Payments",140002,"rentLicPay_ForDate",DBNull.Value) },
            { "unknown billing boundary outside sequence", s => both(s,"Payments",140000,"rentLicPay_ForDate",DBNull.Value) },
            { "missing actual cash date", s => both(s,"Payments",140002,"rentLicPay_PaymentDate",DBNull.Value) },
            { "null receipt amount", s => both(s,"Payments",140002,"rentLicPay_Amount",DBNull.Value) },
            { "zero receipt amount", s => both(s,"Payments",140002,"rentLicPay_Amount",0f) },
            { "negative receipt amount", s => both(s,"Payments",140002,"rentLicPay_Amount",-40f) },
            { "unequal exact amount", s => both(s,"Payments",140002,"rentLicPay_Amount",41f) },
            { "zero installment charge", s => both(s,"Details",14007,"rd_amount",0f) },
            { "null paid state", s => both(s,"Details",14007,"rd_isPaid",DBNull.Value) },
            { "missing installment start", s => both(s,"Details",14007,"rd_fromDate",DBNull.Value) },
            { "partial calendar start", s => both(s,"Details",14007,"rd_fromDate",new DateTime(2024,7,2)) },
            { "partial calendar end", s => both(s,"Details",14007,"rd_toDate",new DateTime(2024,7,30)) },
            { "missing destination month", s => { foreach(string prefix in new[]{"Source","Target"}) s.Tables[prefix+"Details"].Rows.Remove(SequenceRow(s,prefix+"Details",14007)); } },
            { "duplicate calendar destination", s => { both(s,"Details",14010,"rd_fromDate",new DateTime(2024,7,1)); both(s,"Details",14010,"rd_toDate",new DateTime(2024,7,31)); } },
            { "foreign receipt occupies destination", s => both(s,"Payments",141001,"rentLicencesDetailsID",14007) },
            { "outside receipt occupies destination", s => both(s,"Payments",140000,"rentLicencesDetailsID",14007) },
            { "moving receipt would uncover an old installment", s => both(s,"Payments",140008,"rentLicencesDetailsID",14009) }
        };
        foreach (var conflict in conflicts)
        {
            var invalid = original.Copy(); conflict.Value(invalid);
            Rejected(() => LegacyLicencePaymentReconciliation.EnableReceiptSequenceRepair(invalid, 140, firstMonth, anchors), "sequence rejects " + conflict.Key);
        }
        var midmonthBounds = original.Copy();
        both(midmonthBounds, "Rentals", 140, "rentLicense_from", new DateTime(2024, 1, 15));
        both(midmonthBounds, "Rentals", 140, "rentLicense_to", new DateTime(2024, 8, 15));
        LegacyLicencePaymentReconciliation.EnableReceiptSequenceRepair(midmonthBounds, 140, firstMonth, anchors);
        Check(midmonthBounds.Tables["Plan"].Rows.Count == 8, "valid equal midmonth contract bounds preserve their calendar boundary months");
        foreach (int[] invalidAnchors in new[] { new int[0], new[] { 140003,140003 }, new[] { -1 }, new[] { 999999 }, new[] { 141001 }, new[] { 140000 } })
        {
            var invalid = original.Copy();
            Rejected(() => LegacyLicencePaymentReconciliation.EnableReceiptSequenceRepair(invalid, 140, firstMonth, invalidAnchors), "missing, duplicate, foreign or out-of-bound anchor rejected");
        }
        foreach (DateTime invalidStart in new[] { new DateTime(2024,1,2), new DateTime(2024,1,1,1,0,0), new DateTime(1752,12,1) })
        {
            var invalid = original.Copy();
            Rejected(() => LegacyLicencePaymentReconciliation.EnableReceiptSequenceRepair(invalid, 140, invalidStart, anchors), "sequence start must be a supported full calendar month");
        }
        foreach (string policy in new[] { "CalendarMonth", "ContractOrdinal" })
        {
            var invalid = original.Copy();
            if (!invalid.Tables["Meta"].Columns.Contains("MonthPolicy")) invalid.Tables["Meta"].Columns.Add("MonthPolicy");
            invalid.Tables["Meta"].Rows[0]["MonthPolicy"] = policy;
            Rejected(() => LegacyLicencePaymentReconciliation.EnableReceiptSequenceRepair(invalid, 140, firstMonth, anchors), "sequence cannot mix with " + policy);
        }
        var incompatible = LegacyLicencePaymentReconciliation.Preview(targetConnection, sourceDatabase, true);
        Rejected(() => LegacyLicencePaymentReconciliation.EnableReceiptSequenceRepair(incompatible, 140, firstMonth, anchors), "sequence cannot use installment amount replacement policy");
        incompatible = original.Copy(); incompatible.Tables.Add(new DataTable("BillingDateCorrections"));
        Rejected(() => LegacyLicencePaymentReconciliation.EnableReceiptSequenceRepair(incompatible, 140, firstMonth, anchors), "sequence cannot mix explicit billing corrections");
        incompatible = package.Copy();
        Rejected(() => LegacyLicencePaymentReconciliation.EnableCalendarMonths(incompatible), "calendar mode cannot replace reviewed sequence metadata");
        incompatible = package.Copy();
        Rejected(() => LegacyLicencePaymentReconciliation.EnableContractMonthRepair(incompatible, 140), "contract mode cannot replace reviewed sequence metadata");
        incompatible = package.Copy();
        Rejected(() => LegacyLicencePaymentReconciliation.CorrectBillingMonth(incompatible, 140001, 2024, 2), "explicit billing correction cannot modify a reviewed sequence package");

        LegacyLicencePaymentReconciliation.SavePackage(package, packageFile);
        package = LegacyLicencePaymentReconciliation.LoadPackage(packageFile);
        Check(package.Tables["PaidFlagPlan"].Columns["OldIsPaid"].DataType == typeof(bool)
            && package.Tables["Meta"].Columns["SequenceFromMonth"].DataType == typeof(DateTime), "saved sequence package preserves typed metadata and paid-state evidence");
        var tampering = new Dictionary<string, Action<DataSet>> {
            { "missing receipt", s => s.Tables["Plan"].Rows.RemoveAt(0) },
            { "wrong destination", s => s.Tables["Plan"].Rows[0]["NewDetailId"]=14010 },
            { "wrong old link", s => s.Tables["Plan"].Rows[0]["OldDetailId"]=999998 },
            { "wrong old billing date", s => s.Tables["Plan"].Rows[0]["OldForDate"]=new DateTime(2024,1,2) },
            { "wrong new billing date", s => s.Tables["Plan"].Rows[0]["NewForDate"]=new DateTime(2024,1,2) },
            { "missing paid-state plan", s => s.Tables.Remove("PaidFlagPlan") },
            { "missing paid-state row", s => s.Tables["PaidFlagPlan"].Rows.RemoveAt(0) },
            { "wrong paid-state destination", s => s.Tables["PaidFlagPlan"].Rows[0]["DetailId"]=14009 },
            { "clearing a paid state", s => s.Tables["PaidFlagPlan"].Rows[0]["NewIsPaid"]=false },
            { "wrong original paid state", s => s.Tables["PaidFlagPlan"].Rows[0]["OldIsPaid"]=true },
            { "wrong paid-state receipt", s => s.Tables["PaidFlagPlan"].Rows[0]["PaymentId"]=140000 },
            { "wrong paid-state rental", s => s.Tables["PaidFlagPlan"].Rows[0]["RentalId"]=141 },
            { "changed sequence anchor order", s => s.Tables["Meta"].Rows[0]["SequenceFirstPaymentIds"]="140001,140003" },
            { "changed sequence start", s => s.Tables["Meta"].Rows[0]["SequenceFromMonth"]=new DateTime(2024,2,1) },
            { "changed sequence rental", s => s.Tables["Meta"].Rows[0]["SequenceRentalId"]=141 },
            { "unreviewed installment dates", s => s.Tables.Add(new DataTable("DetailDatePlan")) }
        };
        foreach (var mutation in tampering)
        {
            var invalid = package.Copy(); mutation.Value(invalid);
            Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, invalid, false), "sequence package rejects " + mutation.Key);
        }
        Unchanged(before, false, "sequence preview and rejected packages preserve all six tables");
        foreach (string connectionString in new[] { Connection(sourceDatabase), targetConnection })
            foreach (string table in new[] { "RentLicenses", "RentLicensesDetails", "RentLicensesPayment" })
            {
                string key = table == "RentLicenses" ? "rentLicenseID" : table == "RentLicensesDetails" ? "rentLicencesDetailsID" : "rentLicensePaymentID";
                int id = table == "RentLicenses" ? 141 : table == "RentLicensesDetails" ? 14102 : 141001;
                string oldNote = table == "RentLicenses" ? "Keep rental" : table == "RentLicensesDetails" ? "Keep detail" : "Keep receipt";
                Sql(connectionString, "UPDATE dbo." + table + " SET CustomNote=N'Later outside client edit' WHERE " + key + "=" + id + ";");
                var drift = Snapshot();
                Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "sequence freezes all six complete snapshots including outside rental " + table);
                Unchanged(drift, false, "sequence preserves source or target client drift");
                Sql(connectionString, "UPDATE dbo." + table + " SET CustomNote=N'" + oldNote + "' WHERE " + key + "=" + id + ";");
            }
        TargetSql("CREATE TRIGGER dbo.RejectSequenceDetailTrigger ON dbo.RentLicensesDetails AFTER UPDATE AS BEGIN RETURN; END;");
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "sequence rejects enabled detail update triggers before receipt changes");
        Unchanged(before, false, "enabled detail trigger causes no partial receipt updates");
        TargetSql("DROP TRIGGER dbo.RejectSequenceDetailTrigger;");
        TargetSql("ALTER TABLE dbo.RentLicensesDetails WITH CHECK ADD CONSTRAINT CK_TestSequencePaid CHECK(rentLicencesDetailsID<>14007 OR rd_isPaid=0);");
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "paid-state constraint fails after receipt writes");
        Unchanged(before, false, "failed paid-state write atomically rolls back all receipt dates and links");
        TargetSql("ALTER TABLE dbo.RentLicensesDetails DROP CONSTRAINT CK_TestSequencePaid;");
        LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false);
        VerifyExactPackageResult(package, "receipt sequence changes only approved links, billing dates and false-to-true states");
        var afterBalances = LegacyReportBalances();
        foreach (var balance in balancesBefore) Check(afterBalances[balance.Key] <= balance.Value, "sequence cannot increase receipt-based balance " + balance.Key);
        Check(Convert.ToInt32(Sql(targetConnection,"SELECT COUNT(*) FROM dbo.RentLicensesDetails WHERE rentLicenseID=140 AND rd_isPaid=1")) == 9, "eight sequenced months plus earlier paid month remain paid");
        Check(Convert.ToInt32(Sql(targetConnection,"SELECT COUNT(*) FROM dbo.RentLicensesDetails WHERE rentLicencesDetailsID IN(14009,14010,14102) AND rd_isPaid=0")) == 3, "unassigned tail and other rental stay unpaid");
        Check(Convert.ToBoolean(Sql(targetConnection,"SELECT rd_isPaid FROM dbo.RentLicensesDetails WHERE rentLicencesDetailsID=14101")), "removing a foreign stale link preserves that other rental's paid state");
        var applied = Snapshot();
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, false), "receipt sequence package cannot replay");
        Unchanged(applied, false, "sequence replay preserves exact applied result");
        var noOp = original.Copy();
        foreach (string prefix in new[] { "Source", "Target" })
        {
            foreach (DataRow change in package.Tables["Plan"].Rows)
            {
                DataRow receipt = SequenceRow(noOp, prefix + "Payments", (int)change["PaymentId"]);
                receipt["rentLicencesDetailsID"] = change["NewDetailId"]; receipt["rentLicPay_ForDate"] = change["NewForDate"];
            }
            foreach (DataRow change in package.Tables["PaidFlagPlan"].Rows) SequenceRow(noOp, prefix + "Details", (int)change["DetailId"])["rd_isPaid"] = true;
        }
        Rejected(() => LegacyLicencePaymentReconciliation.EnableReceiptSequenceRepair(noOp, 140, firstMonth, anchors), "already correct complete sequence cannot create a no-op repair");
        TargetSql("UPDATE dbo.RentLicensesDetails SET CustomNote=N'Later paid detail edit' WHERE rentLicencesDetailsID=14007;");
        var rollbackDrift = Snapshot();
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, true), "sequence rollback cannot overwrite later installment edits");
        Unchanged(rollbackDrift, false, "rollback preserves later installment edit");
        TargetSql("UPDATE dbo.RentLicensesDetails SET CustomNote=N'Keep detail' WHERE rentLicencesDetailsID=14007;");
        TargetSql("ALTER TABLE dbo.RentLicensesDetails WITH CHECK ADD CONSTRAINT CK_TestSequenceRollback CHECK(rentLicencesDetailsID<>14007 OR rd_isPaid=1);");
        Rejected(() => LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, true), "sequence rollback paid-state constraint fails after receipt restoration");
        Unchanged(applied, false, "failed rollback preserves all applied receipt dates, links and paid states atomically");
        TargetSql("ALTER TABLE dbo.RentLicensesDetails DROP CONSTRAINT CK_TestSequenceRollback;");
        LegacyLicencePaymentReconciliation.Apply(targetConnection, sourceDatabase, package, true);
        Unchanged(before, false, "sequence rollback restores all six original tables exactly");
        Console.WriteLine("PASS: approved receipt sequence, stable chronology, exact timestamps, newly paid destinations, independent amounts, six-table drift/tamper guards and atomic rollback");
    }

    private static int Main(string[] args)
    {
        var created = new List<string>();
        try
        {
            var entry = XDocument.Load(args[0]).Root.Element("connectionStrings").Elements("add")
                .Single(e => (string)e.Attribute("name") == "BarakeitAlkheirEntities");
            masterConnection = new SqlConnectionStringBuilder((string)entry.Attribute("connectionString")) { InitialCatalog = "master" }.ConnectionString;
            string id = Guid.NewGuid().ToString("N");
            sourceDatabase = Prefix + id + "_B4";
            targetDatabase = Prefix + id + "_After";
            targetConnection = Connection(targetDatabase);
            foreach (string database in new[] { sourceDatabase, targetDatabase })
            {
                Sql(masterConnection, "CREATE DATABASE [" + database + "]");
                created.Add(database);
            }
            string packageDirectory = Path.Combine(args[1], id);
            Directory.CreateDirectory(packageDirectory);
            Verify(Path.Combine(packageDirectory, "reviewed-package.xml"));
            VerifyAuthoritativeAmounts(Path.Combine(packageDirectory, "installment-amount-package.xml"));
            VerifyExplicitBillingDates(Path.Combine(packageDirectory, "explicit-billing-month-package.xml"));
            VerifyCalendarMonths(Path.Combine(packageDirectory, "calendar-month-package.xml"));
            VerifyContractReconstruction(Path.Combine(packageDirectory, "contract-month-package.xml"));
            VerifyReceiptSequence(Path.Combine(packageDirectory, "receipt-sequence-package.xml"));
            Console.WriteLine("PASS: " + checks + " legacy receipt reconciliation assertions; customer catalogs never opened.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("Legacy reconciliation verification failed: " + error.GetType().Name + " / " + error.Message + "\n" + error.StackTrace);
            return 1;
        }
        finally
        {
            if (created.Count != 0) SqlConnection.ClearAllPools();
            foreach (string database in created)
            {
                if (!database.StartsWith(Prefix, StringComparison.Ordinal) || (database != sourceDatabase && database != targetDatabase))
                    throw new InvalidOperationException("Refusing to remove a non-test database.");
                Sql(masterConnection, "ALTER DATABASE [" + database + "] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [" + database + "]");
            }
            if (created.Count != 0) Console.WriteLine("Disposable B4/After test databases removed.");
        }
    }
}
