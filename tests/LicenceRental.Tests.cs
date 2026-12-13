using System;
using System.Data;
using System.Data.SqlClient;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Xml.Linq;
using BarakalAlkheir;
using BarakalAlkheir.Lic;
using BarakalAlkheir.Model;

internal static class LicenceRentalTests
{
    private static int assertions;
    private static string provider;
    private static string entity;
    private static LicenseRentalWorkflow workflow;

    private static void Check(bool condition, string description)
    {
        assertions++;
        if (!condition) throw new Exception("FAIL: " + description);
    }

    private static void Reject(Action action, string description)
    {
        bool rejected = false;
        try { action(); } catch (InvalidOperationException) { rejected = true; }
        Check(rejected, description);
    }

    private static BarakeitAlkheirEntities Db() { return new BarakeitAlkheirEntities(entity); }
    private static object Sql(string text)
    {
        using (var connection = new SqlConnection(provider))
        using (var command = new SqlCommand(text, connection))
        {
            connection.Open();
            command.CommandTimeout = 30;
            return command.ExecuteScalar();
        }
    }
    private static DateTime? Version(int id) { using (var db = Db()) return db.RentLicenses.Single(r => r.rentLicenseID == id).edited_Date; }
    private static RentLicensesDetail[] Details(int id) { using (var db = Db()) return db.RentLicensesDetails.Where(d => d.rentLicenseID == id).OrderBy(d => d.rd_mNo).ToArray(); }
    private static RentLicensesDetail Receipt(int id) { using (var db = Db()) return db.RentLicensesDetails.Where(d => d.rd_isPaid == true).Single(p => p.rentLicencesDetailsID == id); }
    private static DateTime? ReceiptToken(int id) { using (var db = Db()) return db.RentLicensesDetails.Single(d => d.rentLicencesDetailsID == id).payment_edited_Date; }
    private static int Pay(int id)
    {
        var detail = Details(id).First(d => d.rd_isPaid == false);
        return workflow.SavePayment(-1, id, detail.rentLicencesDetailsID, LicenseRentalRules.Amount(detail.rd_amount), "TEST", DateTime.Today, 1, null);
    }

    private static void PureRules()
    {
        foreach (string name in new[] { "en-US", "en-GB", "ar-KW" })
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(name);
            Check(LicenseRentalRules.ParsePositiveAmount(125.125m.ToString()) == 125.125m, "amount culture " + name);
            Check(LicenseRentalRules.BillingDate(new DateTime(2026, 9, 16)) == new DateTime(2026, 10, 15), "payment date culture " + name);
            Reject(() => LicenseRentalRules.ParsePositiveAmount("0"), "zero charge " + name);
            Reject(() => LicenseRentalRules.ParsePositiveAmount("-1"), "negative charge " + name);
        }
        Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
        var start = new DateTime(2025, 1, 31);
        Check(LicenseRentalRules.InstalmentStart(start, 3) == new DateTime(2025, 3, 31), "month-end extension anchored to contract");
        Check(LicenseRentalRules.InstalmentEnd(start, 2).AddDays(1) == LicenseRentalRules.InstalmentStart(start, 3), "no overlap");
        Check(LicenseRentalRules.InstalmentStart(new DateTime(2024, 1, 31), 2).Day == 29, "leap year");
        Check(LicenseRentalRules.BillingDate(new DateTime(2025, 12, 11)) == new DateTime(2026, 1, 15), "year rollover");
        Check(LicenseRentalRules.BillingDate(new DateTime(2025, 5, 10)).Month == 5, "cutoff day 10");
        Check(LicenseRentalRules.BillingDate(new DateTime(2025, 5, 11)).Month == 6, "cutoff day 11");
        Check(LicenseRentalReports.InPeriod(new DateTime(2025, 4, 11), true, new DateTime(2025, 5, 1), new DateTime(2025, 5, 1)), "report April 11 belongs to May");
        Check(!LicenseRentalReports.InPeriod(new DateTime(2025, 5, 11), true, new DateTime(2025, 5, 1), new DateTime(2025, 5, 1)), "report May 11 excluded from May");
        Reject(() => LicenseRentalRules.InstalmentStart(start, 0), "zero month");
        Reject(() => LicenseRentalRules.InstalmentEnd(start, 1001), "maximum duration");
        Check(Enumerable.Repeat(LicenseRentalRules.Amount(0.1f), 10).Sum() == 1m, "decimal total avoids binary float accumulation");
    }

    private static void DateFormats()
    {
        CultureInfo original = Thread.CurrentThread.CurrentCulture;
        try
        {
            foreach (string name in new[] { "en-US", "en-GB", "ar-KW", "ar-SA", "th-TH" })
            {
                var culture = new CultureInfo(name, false);
                culture.DateTimeFormat.DateSeparator = "-";
                culture.DateTimeFormat.ShortDatePattern = "yyyy-MM-dd";
                Thread.CurrentThread.CurrentCulture = culture;
                Check(LicenseRentalRules.FormatDate(new DateTime(2026, 4, 5)) == "05/04/2026", "unambiguous day/month order " + name);
                Check(LicenseRentalRules.FormatDate(new DateTime(2026, 9, 16)) == "16/09/2026", "Gregorian date and literal slash " + name);
                Check(LicenseRentalRules.FormatDate(new DateTime(2024, 2, 29)) == "29/02/2024", "leap date display " + name);
                foreach (Type type in new[] { typeof(frmRentALicense), typeof(frmRentLicensePayment), typeof(PaymentDialog), typeof(frmChangeRentingAmount),
                    typeof(frmPaymentReport), typeof(frmLicenseMainPage), typeof(frmRentingPaymentDetails) })
                using (var form = type == typeof(PaymentDialog)
                    ? new PaymentDialog(new PaymentContract(), new RentLicensesDetail(), true, -1)
                    : (System.Windows.Forms.Form)Activator.CreateInstance(type))
                {
                    foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
                    {
                        var native = field.GetValue(form) as System.Windows.Forms.DateTimePicker;
                        var telerik = field.GetValue(form) as Telerik.WinControls.UI.RadDateTimePicker;
                        if (native == null && telerik == null) continue;
                        string format = native != null ? native.CustomFormat : telerik.CustomFormat;
                        foreach (DateTime date in new[] { new DateTime(2026, 4, 5), new DateTime(2026, 9, 16), new DateTime(2024, 2, 29) })
                        {
                            string actual;
                            if (native != null) { IntPtr handle = native.Handle; native.Value = date; actual = native.Text; }
                            else { IntPtr handle = telerik.Handle; telerik.Value = date; actual = telerik.Text; }
                            string expected = date.ToString(format, CultureInfo.InvariantCulture);
                            Check(actual == expected, "date control " + type.Name + "." + field.Name + " " + name + " expected " + expected + " got " + actual);
                        }
                    }
                }
            }
        }
        finally { Thread.CurrentThread.CurrentCulture = original; }
    }

    private static void CreateFixture(string fixture)
    {
        Sql(File.ReadAllText(fixture));
        Sql("INSERT dbo.CompanyLicences(isActive,isMainLicences,licenseNo,commercialName) VALUES(1,0,N'TEST-1',N'Test licence');" +
            "INSERT dbo.CompanyLicences(isActive,isMainLicences,licenseNo,commercialName) VALUES(1,0,N'TEST-2',N'Test licence 2');" +
            "INSERT dbo.Customers(customer_Name,customer_active) VALUES(N'Test customer',1); INSERT dbo.Employees(emp_isMandoub,emp_namefullar) VALUES(1,N'Test collector');");
        MainClass.userID = 1;
        MainClass.userGroupID = 1;
        MainClass.isSuperUser = true;
        workflow = new LicenseRentalWorkflow(entity);
    }

    private static void Integration(string fixture, string output, string constraints)
    {
        CreateFixture(fixture);
        DateTime start = new DateTime(2025, 1, 31);
        int rental = workflow.SaveRental(-1, 1, 1, "ORIGINAL", start, 2, 1, 100m, null);
        Check(Details(rental).Length == 2, "create two instalments");
        Reject(() => workflow.SaveRental(-1, 1, 1, "DUPLICATE", start, 2, 1, 100m, null), "duplicate active licence");
        Reject(() => workflow.SaveRental(-1, 2, 1, "ZERO", start, 2, 1, 0m, null), "zero rate rejected transactionally");
        Check(Convert.ToInt32(Sql("SELECT COUNT(*) FROM dbo.RentLicenses")) == 1, "rejected create rolled back");
        workflow.SaveRental(rental, 1, 1, "ORIGINAL", start, 3, 1, 0m, Version(rental));
        Check(Details(rental)[2].rd_fromDate == new DateTime(2025, 3, 31), "database extension date");
        int firstReceipt = Pay(rental);
        var first = Details(rental)[0];
        Reject(() => workflow.SavePayment(-1, rental, first.rentLicencesDetailsID, 100m, "DUP", DateTime.Today, 1, null), "duplicate receipt rejected");
        workflow.ChangeRate(rental, new DateTime(2025, 2, 28), 150m, Version(rental));
        var changed = Details(rental);
        Check(changed[0].rd_amount == 100f && changed[1].rd_amount == 150f && changed[2].rd_amount == 150f, "rate change preserves paid month");
        workflow.SaveRental(rental, 1, 1, "ORIGINAL", start, 4, 2, 0m, Version(rental));
        Check(Details(rental).Select(d => d.rd_amount).SequenceEqual(new float?[] { 100, 150, 150, 150 }), "edit and extension preserve scheduled rates");
        using (var db = Db()) Check(db.RentLicenses.Single(r => r.rentLicenseID == rental).rentLicense_DamanAmount == 550f, "contract total follows schedule");
        Reject(() => workflow.SaveRental(rental, 2, 1, "MOVE", start, 4, 1, 0m, Version(rental)), "paid rental cannot change licence");
        var next = Details(rental)[1];
        Reject(() => workflow.SavePayment(-1, rental, next.rentLicencesDetailsID, 100m, "STALE", DateTime.Today, 1, null), "stale charge rejected");
        Reject(() => workflow.SavePayment(-1, rental, next.rentLicencesDetailsID, 150m, "COLLECTOR", DateTime.Today, -1, null), "collector required");
        var receipt = Receipt(firstReceipt);
        workflow.SavePayment(firstReceipt, rental, first.rentLicencesDetailsID, 100m, "EDITED", new DateTime(2025, 2, 20), 1, receipt.payment_edited_Date);
        Reject(() => workflow.SavePayment(firstReceipt, rental, first.rentLicencesDetailsID, 100m, "STALE EDIT", DateTime.Today, 1, receipt.payment_edited_Date), "stale receipt edit rejected");
        receipt = Receipt(firstReceipt);
        Check(receipt.rentLicPay_VouNo == "EDITED" && receipt.rentLicenseID == rental && receipt.rentLicencesDetailsID == first.rentLicencesDetailsID, "receipt edit retains links");
        Check(Details(rental)[0].rd_isPaid == true, "paid flag saved");
        Reject(() => workflow.CloseRental(rental), "unpaid rental cannot close");
        workflow.DeletePayment(firstReceipt, rental, receipt.payment_edited_Date);
        Check(Details(rental)[0].rd_isPaid == false, "delete unsets paid flag");
        Check(Convert.ToInt32(Sql("SELECT COUNT(*) FROM dbo.RentLicensesDetails WHERE rd_isPaid=1")) == 0, "delete clears receipt without deleting installment");

        Sql("CREATE TRIGGER dbo.LicenceTestRejectReceipt ON dbo.RentLicensesDetails AFTER UPDATE AS BEGIN RAISERROR('TEST ROLLBACK',16,1); ROLLBACK TRANSACTION; END");
        bool failed = false;
        try { Pay(rental); } catch { failed = true; }
        Check(failed && Details(rental)[0].rd_isPaid == false && Convert.ToInt32(Sql("SELECT COUNT(*) FROM dbo.RentLicensesDetails WHERE rd_isPaid=1")) == 0, "receipt and paid flag roll back together");
        Sql("DROP TRIGGER dbo.LicenceTestRejectReceipt");

        int successes = 0, conflicts = 0;
        var gate = new ManualResetEvent(false);
        var errors = new System.Collections.Generic.List<Exception>();
        ThreadStart payOnce = () => {
            gate.WaitOne();
            try { workflow.SavePayment(-1, rental, first.rentLicencesDetailsID, 100m, "RACE", DateTime.Today, 1, null); Interlocked.Increment(ref successes); }
            catch (RentalChangedException) { Interlocked.Increment(ref conflicts); }
            catch (Exception ex) { lock (errors) errors.Add(ex); }
        };
        var a = new Thread(payOnce); var b = new Thread(payOnce); a.Start(); b.Start(); gate.Set(); a.Join(); b.Join();
        if (errors.Count > 0) throw errors[0];
        Check(successes == 1 && conflicts == 1, "concurrent payment has exactly one winner");
        Check(Receipt(firstReceipt).payment_edited_Date != receipt.payment_edited_Date, "re-payment cannot reuse deleted receipt edit token");
        Reject(() => workflow.SavePayment(firstReceipt, rental, first.rentLicencesDetailsID, 100m, "OLD RECEIPT", DateTime.Today, 1, receipt.payment_edited_Date), "deleted receipt cannot edit a new payment on the same installment");
        workflow.SaveRental(rental, 1, 1, "ORIGINAL", start, 2, 2, 0m, Version(rental));
        Check(Details(rental).Length == 2, "shortening removes only unpaid tail");
        Pay(rental);
        Reject(() => workflow.SaveRental(rental, 1, 1, "SHORT", start, 1, 2, 0m, Version(rental)), "shortening across paid month rejected");

        int historicalReceipt;
        using (var db = Db()) historicalReceipt = db.RentLicensesDetails.Where(d => d.rd_isPaid == true).First(p => p.rentLicenseID == rental).rentLicencesDetailsID;
        // Deliberately corrupt only the disposable fixture to exercise fail-closed paths.
        Sql("UPDATE dbo.RentLicensesDetails SET rd_isPaid=0 WHERE rentLicencesDetailsID=" + historicalReceipt);
        Reject(() => workflow.CloseRental(rental), "unpaid installment with receipt metadata blocks closure");
        Reject(() => workflow.DeletePayment(historicalReceipt, rental, ReceiptToken(historicalReceipt)), "invalid receipt state blocks deletion");
        Sql("UPDATE dbo.RentLicensesDetails SET rd_isPaid=1 WHERE rentLicencesDetailsID=" + historicalReceipt);
        Check(Receipt(historicalReceipt).payment_addedBy == 1, "receipt audit user retained separately from schedule audit");
        workflow.CloseRental(rental);
        Reject(() => workflow.DeletePayment(historicalReceipt, rental, Receipt(historicalReceipt).payment_edited_Date), "closed rental is financially read-only");
        int replacement = workflow.SaveRental(-1, 1, 1, "REPLACEMENT", new DateTime(2025, 5, 1), 2, 1, 200m, null);
        Check(replacement != rental, "licence can be re-rented after closure");
        Reject(() => workflow.SavePayment(historicalReceipt, replacement, first.rentLicencesDetailsID, 100m, "MOVE", DateTime.Today, 1, null), "receipt cannot move to replacement");
        int other = workflow.SaveRental(-1, 2, 1, "OTHER", new DateTime(2025, 5, 1), 1, 1, 200m, null);
        MainClass.isSuperUser = false;
        Reject(() => workflow.CloseRental(other), "operation permission enforced without toolbar");
        MainClass.isSuperUser = true;
        workflow.DeleteRental(other);
        int precise = workflow.SaveRental(-1, 2, 1, "PRECISION", start, 12, 1, 100.1234m, null);
        Check(Details(precise).Length == 12, "valid charges are not rejected because REAL contract summary rounds");
        DateTime? oldVersion = Version(precise);
        workflow.SaveRental(precise, 2, 1, "PRECISION EDIT", start, 12, 2, 0m, oldVersion);
        Reject(() => workflow.SaveRental(precise, 2, 1, "STALE RENTAL", start, 12, 3, 0m, oldVersion), "stale rental edit rejected");
        Reject(() => workflow.ChangeRate(precise, start.AddYears(2), 200m, Version(precise)), "rate date must affect an unpaid instalment");
        workflow.DeleteRental(precise);
        using (var db = Db()) {
            var totals = LicenseRentalReports.PaidByInstalment(db);
            Check(totals.Values.Sum() == 250m, "receipt and schedule reporting totals reconcile");
        }
        FormChecks(output, historicalReceipt, rental);
        CorrectionChecks(output, constraints, historicalReceipt);
        Sql(File.ReadAllText(constraints));
        Sql(File.ReadAllText(constraints));
        Check(Convert.ToInt32(Sql("SELECT COUNT(*) FROM sys.check_constraints WHERE name='CK_LicenceInstalment_PaymentState' AND is_disabled=0 AND is_not_trusted=0")) == 1, "payment-state constraint installed idempotently");
        bool badStateBlocked = false;
        try { Sql("UPDATE dbo.RentLicensesDetails SET rd_isPaid=0 WHERE rentLicencesDetailsID=" + historicalReceipt); }
        catch (SqlException) { badStateBlocked = true; }
        Check(badStateBlocked, "database prevents unpaid installment with receipt metadata");
        Check(Convert.ToInt32(Sql("SELECT COUNT(*) FROM sys.tables WHERE name='RentLicensesPayment'")) == 0, "payment table absent from generated schema");
        string rollback = Path.Combine(Path.GetDirectoryName(constraints), "licence-rental-integrity-rollback.sql");
        Sql(File.ReadAllText(rollback));
        Sql(File.ReadAllText(rollback));
        Check(Convert.ToInt32(Sql("SELECT COUNT(*) FROM sys.check_constraints WHERE name='CK_LicenceInstalment_PaymentState'")) == 0, "constraint rollback is idempotent");
        Check(Convert.ToInt32(Sql("SELECT COUNT(*) FROM dbo.RentLicensesDetails WHERE rd_isPaid=1")) == 2, "constraint rollback preserves payments");
        CalendarScheduleChecks(output);
        IrregularHistoryPaymentChecks();
    }

    private static void IrregularHistoryPaymentChecks()
    {
        DateTime start = new DateTime(2025, 1, 1);
        int rental = workflow.SaveRental(-1, 2, 1, "IRREGULAR", start, 6, 1, 55m, null);
        for (int i = 0; i < 4; i++) Pay(rental);
        // Model unrepaired legacy history: paid ordinal 2 sits on March, duplicating ordinal 3 and leaving February uncovered.
        Sql("UPDATE dbo.RentLicensesDetails SET rd_fromDate='20250301',rd_toDate='20250331' WHERE rd_mNo=2 AND rentLicenseID=" + rental);
        string before = RentalSnapshot(rental);
        Reject(() => workflow.SaveRental(rental, 2, 1, "IRREGULAR EDIT", start, 6, 2, 0m, Version(rental)), "contract edit still rejects irregular paid history");
        Reject(() => workflow.SavePayment(-1, rental, Details(rental)[5].rentLicencesDetailsID, 55m, "SKIP", DateTime.Today, 1, null),
            "irregular history still requires the earliest unpaid instalment");
        Check(RentalSnapshot(rental) == before, "irregular history rejections are atomic");
        int fifth = Details(rental)[4].rentLicencesDetailsID;
        int paid = Pay(rental);
        Check(paid == fifth && Receipt(paid).rd_isPaid == true, "irregular paid history does not block paying the next unpaid instalment");
        Check(Details(rental)[1].rd_fromDate == new DateTime(2025, 3, 1), "payment leaves irregular paid history unchanged");
        workflow.SavePayment(paid, rental, paid, 55m, "IRREGULAR EDIT", DateTime.Today, 1, ReceiptToken(paid));
        Check(Receipt(paid).rentLicPay_VouNo == "IRREGULAR EDIT", "irregular paid history does not block receipt edits");
        workflow.DeletePayment(paid, rental, ReceiptToken(paid));
        Check(Details(rental)[4].rd_isPaid == false, "irregular paid history does not block receipt deletion");
        foreach (string mutation in new[] { "rentLicPay_VouNo=N'UNPAID RESIDUE'", "rd_fromDate=NULL", "rd_amount=NULL" })
        {
            Sql("UPDATE dbo.RentLicensesDetails SET " + mutation + " WHERE rd_mNo=6 AND rentLicenseID=" + rental);
            Reject(() => workflow.SavePayment(-1, rental, fifth, 55m, "BAD UNPAID", DateTime.Today, 1, null), "invalid unpaid instalment still blocks payments: " + mutation);
            Sql("UPDATE dbo.RentLicensesDetails SET rentLicPay_VouNo=NULL,rd_fromDate='20250601',rd_amount=55 WHERE rd_mNo=6 AND rentLicenseID=" + rental);
        }
        Sql("UPDATE dbo.RentLicensesDetails SET rd_isPaid=NULL WHERE rd_mNo=1 AND rentLicenseID=" + rental);
        Reject(() => Pay(rental), "missing paid flag still blocks payments");
        Sql("UPDATE dbo.RentLicensesDetails SET rd_isPaid=1 WHERE rd_mNo=1 AND rentLicenseID=" + rental);
        Pay(rental);
        Check(Details(rental).Count(d => d.rd_isPaid == true) == 5, "payment succeeds after unpaid rows are valid again");
        // Synthetic rental with payments is removed directly only to isolate later harness runs.
        Sql("DELETE dbo.RentLicensesDetails WHERE rentLicenseID=" + rental + "; DELETE dbo.RentLicenses WHERE rentLicenseID=" + rental);
        Console.WriteLine("PASS: payments ignore irregular paid history while contract edits and unpaid-row guards stay strict.");
    }

    private static string RentalSnapshot(int rentalId)
    {
        return Convert.ToString(Sql("SELECT * FROM dbo.RentLicenses WHERE rentLicenseID=" + rentalId + " FOR XML RAW"))
            + Convert.ToString(Sql("SELECT * FROM dbo.RentLicensesDetails WHERE rentLicenseID=" + rentalId + " ORDER BY rd_mNo,rentLicencesDetailsID FOR XML RAW"));
    }

    private static void CalendarScheduleChecks(string output)
    {
        DateTime contractStart = new DateTime(2025, 8, 15);
        int rental = workflow.SaveRental(-1, 2, 1, "CALENDAR", contractStart, 3, 1, 40m, null);
        // Model a reviewed date-only repair: contract/audit/charges remain unchanged; the paid sequence has a month gap.
        Sql("UPDATE dbo.RentLicensesDetails SET rd_fromDate=CASE rd_mNo WHEN 1 THEN '20250901' WHEN 2 THEN '20251101' ELSE '20251201' END," +
            "rd_toDate=CASE rd_mNo WHEN 1 THEN '20250930' WHEN 2 THEN '20251130' ELSE '20251231' END WHERE rentLicenseID=" + rental);
        DateTime? originalContractEnd;
        using (var db = Db()) originalContractEnd = db.RentLicenses.Single(r => r.rentLicenseID == rental).rentLicense_to;
        var original = Details(rental);
        int receipt = Pay(rental);
        Check(Receipt(receipt).rd_fromDate == new DateTime(2025, 9, 1), "payment accepts normalized month without changing dates");
        string paidBefore = Convert.ToString(Sql("SELECT * FROM dbo.RentLicensesDetails WHERE rentLicencesDetailsID=" + receipt + " FOR XML RAW"));
        workflow.SaveRental(rental, 2, 1, "CALENDAR EDIT", contractStart, 3, 2, 0m, Version(rental));
        using (var db = Db()) Check(db.RentLicenses.Single(r => r.rentLicenseID == rental).rentLicense_to == originalContractEnd,
            "metadata edit preserves original contract end after calendar normalization");
        Check(Details(rental).Select(d => d.rd_fromDate).SequenceEqual(original.Select(d => d.rd_fromDate)), "metadata edit preserves corrected dates and gaps");
        FormChecks(output, 0, rental, false, true);
        workflow.SaveRental(rental, 2, 1, "CALENDAR EXTEND", contractStart, 5, 2, 0m, Version(rental));
        var extended = Details(rental);
        Check(extended[3].rd_fromDate == new DateTime(2026, 1, 1) && extended[3].rd_toDate == new DateTime(2026, 1, 31)
            && extended[4].rd_fromDate == new DateTime(2026, 2, 1) && extended[4].rd_toDate == new DateTime(2026, 2, 28),
            "calendar extension follows actual last month across year and February");
        using (var db = Db()) Check(db.RentLicenses.Single(r => r.rentLicenseID == rental).rentLicense_to == new DateTime(2026, 2, 28),
            "extension end follows appended schedule");
        Check(Convert.ToString(Sql("SELECT * FROM dbo.RentLicensesDetails WHERE rentLicencesDetailsID=" + receipt + " FOR XML RAW")) == paidBefore,
            "rental edit and extension preserve every paid period field");
        Reject(() => workflow.CloseRental(rental), "calendar rental cannot close with unpaid periods");
        string before = RentalSnapshot(rental);
        var fifth = extended[4];
        Reject(() => workflow.SavePayment(-1, rental, fifth.rentLicencesDetailsID, 40m, "OUT OF ORDER", DateTime.Today, 1, null),
            "normalized calendar still requires earliest unpaid period");
        Check(RentalSnapshot(rental) == before, "out-of-order payment rejection is atomic");

        // Each mutation is confined to the disposable fixture and restored before the next case.
        string[] invalid = {
            "rd_mNo=1", "rd_mNo=6", "rd_fromDate='20250901',rd_toDate='20250930'",
            "rd_fromDate='20250801',rd_toDate='20250831'", "rd_fromDate='20251102'",
            "rd_toDate='20251201'", "rd_fromDate=NULL", "rd_toDate=NULL", "rd_amount=-1", "rd_amount=NULL", "rd_isPaid=NULL",
            "rentLicPay_VouNo=N'INVALID UNPAID RECEIPT'"
        };
        int second = extended[1].rentLicencesDetailsID;
        foreach (string mutation in invalid)
        {
            Sql("UPDATE dbo.RentLicensesDetails SET " + mutation + " WHERE rentLicencesDetailsID=" + second);
            string invalidBefore = RentalSnapshot(rental);
            Reject(() => workflow.SaveRental(rental, 2, 1, "INVALID", contractStart, 5, 2, 0m, Version(rental)), "calendar guard rejects " + mutation);
            Check(RentalSnapshot(rental) == invalidBefore, "invalid calendar edit leaves all fields unchanged: " + mutation);
            Sql("UPDATE dbo.RentLicensesDetails SET rd_mNo=2,rd_fromDate='20251101',rd_toDate='20251130',rd_amount=40,rd_isPaid=0,rentLicPay_VouNo=NULL WHERE rentLicencesDetailsID=" + second);
        }
        Sql("UPDATE dbo.RentLicenses SET rentLicense_noOfMonths=6 WHERE rentLicenseID=" + rental);
        Reject(() => workflow.ChangeRate(rental, new DateTime(2025, 11, 1), 45m, Version(rental)), "calendar header count mismatch still rejected");
        Sql("UPDATE dbo.RentLicenses SET rentLicense_noOfMonths=5 WHERE rentLicenseID=" + rental);
        workflow.ChangeRate(rental, new DateTime(2025, 11, 1), 45m, Version(rental));
        Check(Details(rental)[0].rd_amount == 40f && Details(rental).Skip(1).All(d => d.rd_amount == 45f), "calendar rate change affects only unpaid future periods");
        Check(Convert.ToString(Sql("SELECT * FROM dbo.RentLicensesDetails WHERE rentLicencesDetailsID=" + receipt + " FOR XML RAW")) == paidBefore,
            "calendar rate change leaves paid historical row untouched");
        workflow.DeletePayment(receipt, rental, ReceiptToken(receipt));
        Check(Details(rental)[0].rd_isPaid == false && Details(rental)[0].rd_fromDate == new DateTime(2025, 9, 1),
            "explicit payment deletion clears only paid state and metadata, not normalized dates");
        for (int i = 0; i < 5; i++) Pay(rental);
        before = RentalSnapshot(rental);
        Reject(() => workflow.SaveRental(rental, 2, 1, "SHORTEN PAID", contractStart, 4, 2, 0m, Version(rental)), "calendar shortening cannot remove a paid period");
        Check(RentalSnapshot(rental) == before, "paid calendar shortening rejection is atomic");
        workflow.CloseRental(rental);
        using (var db = Db()) Check(db.RentLicenses.Single(r => r.rentLicenseID == rental).rentLicense_active == false, "fully paid calendar rental closes");
        Reject(() => workflow.DeletePayment(receipt, rental, ReceiptToken(receipt)), "closed calendar rental remains financially read-only");

        int zero = workflow.SaveRental(-1, 2, 1, "ZERO LEGACY", contractStart, 2, 1, 40m, null);
        Sql("UPDATE dbo.RentLicensesDetails SET rd_fromDate=CASE rd_mNo WHEN 1 THEN '20250801' ELSE '20251001' END," +
            "rd_toDate=CASE rd_mNo WHEN 1 THEN '20250831' ELSE '20251031' END,rd_amount=0 WHERE rentLicenseID=" + zero);
        before = RentalSnapshot(zero);
        Reject(() => Pay(zero), "zero legacy charge cannot create a receipt");
        Check(RentalSnapshot(zero) == before, "zero payment rejection preserves unpaid flags");
        Reject(() => workflow.SaveRental(zero, 2, 1, "ZERO EXTEND", contractStart, 3, 1, 0m, Version(zero)), "zero rate cannot create new extension charges");
        Check(RentalSnapshot(zero) == before, "zero extension rejection is atomic");
        workflow.SaveRental(zero, 2, 1, "ZERO EDIT", contractStart, 2, 2, 0m, Version(zero));
        Check(Details(zero).All(d => d.rd_amount == 0 && d.rd_isPaid == false), "existing zero unpaid charges permit metadata edits without becoming paid");
        Reject(() => workflow.CloseRental(zero), "zero balance does not allow closure of unpaid calendar rows");
        int zeroFirst = Details(zero)[0].rentLicencesDetailsID;
        Sql("UPDATE dbo.RentLicensesDetails SET rd_isPaid=1 WHERE rentLicencesDetailsID=" + zeroFirst);
        Reject(() => workflow.SaveRental(zero, 2, 1, "ZERO PAID", contractStart, 2, 2, 0m, Version(zero)), "zero charge marked paid is rejected");
        Sql("UPDATE dbo.RentLicensesDetails SET rd_isPaid=0 WHERE rentLicencesDetailsID=" + zeroFirst);
        workflow.ChangeRate(zero, new DateTime(2025, 8, 1), 50m, Version(zero));
        workflow.SaveRental(zero, 2, 1, "POSITIVE EXTEND", contractStart, 3, 2, 0m, Version(zero));
        Check(Details(zero)[2].rd_fromDate == new DateTime(2025, 11, 1) && Details(zero)[2].rd_amount == 50,
            "reviewed positive rate enables calendar extension after zero legacy schedule");
        workflow.DeleteRental(zero);
        // Closed synthetic rental is removed directly only to isolate the existing harness's later runs.
        Sql("DELETE dbo.RentLicensesDetails WHERE rentLicenseID=" + rental + "; DELETE dbo.RentLicenses WHERE rentLicenseID=" + rental);
        Console.WriteLine("PASS: normalized calendar lifecycle, gaps, extensions, paid history, zero unpaid charges and strict corruption guards.");
    }
    private static void FormChecks(string output, int receiptId, int rentalId, bool interactive = false, bool calendar = false)
    {
        string config = Path.Combine(output, "LicenceRental.Ui.config");
        new XDocument(new XElement("configuration", new XElement("connectionStrings", new XElement("add",
            new XAttribute("name", "BarakeitAlkheirEntities"), new XAttribute("connectionString", entity),
            new XAttribute("providerName", "System.Data.SqlClient"))))).Save(config);
        var domain = AppDomain.CreateDomain("LicenceRental UI tests", null,
            new AppDomainSetup { ApplicationBase = AppDomain.CurrentDomain.BaseDirectory, ConfigurationFile = config });
        try {
            var smoke = (LicenceRentalFormSmoke)domain.CreateInstanceAndUnwrap(Assembly.GetExecutingAssembly().FullName, typeof(LicenceRentalFormSmoke).FullName);
            if (interactive) smoke.RunInteractive();
            else if (calendar) Check(smoke.CalendarPreview(rentalId), "calendar form previews extension, shortening and restored original contract end");
            else Check(smoke.Run(receiptId, rentalId, output), "historical receipt and Arabic form rendering");
        }
        finally { AppDomain.Unload(domain); File.Delete(config); }
    }

    private static void CorrectionChecks(string output, string constraints, int receiptId)
    {
        string script = Path.Combine(Path.GetDirectoryName(constraints), "Invoke-LicenceRentalCorrection.ps1");
        string config = Path.Combine(output, "LicenceRental.Correction.config");
        string manifest = Path.Combine(output, "correction-test.json");
        string package = Path.Combine(output, "correction-test.clixml");
        new XDocument(new XElement("configuration", new XElement("connectionStrings", new XElement("add",
            new XAttribute("name", "BarakeitAlkheirEntities"), new XAttribute("connectionString", entity),
            new XAttribute("providerName", "System.Data.SqlClient"))))).Save(config);
        string database = new SqlConnectionStringBuilder(provider).InitialCatalog;
        Func<string, bool> run = mode => {
            var start = new System.Diagnostics.ProcessStartInfo("powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -Mode " + mode +
                " -ConfigPath \"" + config + "\" -ExpectedDatabase " + database + " -PackagePath \"" + package +
                "\" -ManifestPath \"" + manifest + "\" -AuditUserId 1") {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
                };
            using (var process = System.Diagnostics.Process.Start(start)) {
                string stdout = process.StandardOutput.ReadToEnd();
                string stderr = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0 && mode != "Apply") Console.Error.WriteLine(stdout + stderr);
                return process.ExitCode == 0;
            }
        };
        try {
            File.Delete(package);
            string original = Receipt(receiptId).rentLicPay_VouNo;
            File.WriteAllText(manifest, "[{\"table\":\"RentLicensesDetails\",\"id\":" + receiptId + ",\"operation\":\"update\",\"reason\":\"Synthetic test\",\"changes\":{\"rentLicPay_VouNo\":\"CORRECTED\"}}]");
            Check(run("Preview") && Receipt(receiptId).rentLicPay_VouNo == original, "correction preview is read-only");
            Check(run("Apply") && Receipt(receiptId).rentLicPay_VouNo == "CORRECTED", "reviewed correction applied");
            Check(!run("Apply"), "stale correction package rejected");
            Check(run("Rollback") && Receipt(receiptId).rentLicPay_VouNo == original, "correction rollback restores original values");
            File.Delete(package);
            int secondId = Convert.ToInt32(Sql("SELECT MAX(rentLicencesDetailsID) FROM dbo.RentLicensesDetails WHERE rd_isPaid=1 AND rentLicencesDetailsID<>" + receiptId));
            File.WriteAllText(manifest, "[{\"table\":\"RentLicensesDetails\",\"id\":" + receiptId + ",\"operation\":\"update\",\"reason\":\"Atomic batch test\",\"changes\":{\"rentLicPay_VouNo\":\"BATCH\"}},{\"table\":\"RentLicensesDetails\",\"id\":" + secondId + ",\"operation\":\"update\",\"reason\":\"Stale second row\",\"changes\":{\"rentLicPay_VouNo\":\"BATCH2\"}}]");
            Check(run("Preview"), "batch preview created");
            Sql("UPDATE dbo.RentLicensesDetails SET editedBy=999 WHERE rentLicencesDetailsID=" + secondId);
            Check(!run("Apply") && Receipt(receiptId).rentLicPay_VouNo == original, "stale second row rolls back first correction");
            Sql("UPDATE dbo.RentLicensesDetails SET editedBy=1 WHERE rentLicencesDetailsID=" + secondId);
            File.Delete(package);
            File.WriteAllText(manifest, "[{\"table\":\"RentLicensesDetails\",\"id\":" + receiptId + ",\"operation\":\"delete\",\"reason\":\"Synthetic deletion rollback test\"}]");
            Check(run("Preview") && run("Apply"), "reviewed deletion applied");
            Check(Convert.ToInt32(Sql("SELECT COUNT(*) FROM dbo.RentLicensesDetails WHERE rd_isPaid=1 AND rentLicencesDetailsID=" + receiptId)) == 0, "deleted receipt absent");
            Check(run("Rollback") && Receipt(receiptId).rentLicPay_VouNo == original, "deleted receipt restored with original identity");
        }
        finally { File.Delete(config); File.Delete(manifest); File.Delete(package); }
    }

    [STAThread]
    private static int Main(string[] args)
    {
#if INTERACTIVE
        // Explicitly compiled test launcher; never uses the configured customer catalog for writes.
        string buildRoot = Directory.GetParent(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\')).FullName;
        string root = Directory.GetParent(buildRoot).Parent.FullName;
        args = new[] { Path.Combine(root, "BarakatAlkhreir", "App.Config"),
            Path.Combine(buildRoot, "empty-fixture.sql"),
            buildRoot, Path.Combine(root, "sql", "licence-rental-integrity.sql") };
#endif
        string createdDatabase = null;
        SqlConnectionStringBuilder master = null;
        try {
#if !INTERACTIVE
            LicenceRentalFormSmoke.RegisterTelerikLicense();
            PureRules();
            DateFormats();
#endif
            if (args.Length == 4) {
                var configuration = XDocument.Load(args[0]);
                string configured = configuration.Root.Element("connectionStrings").Elements("add").Single(e => (string)e.Attribute("name") == "BarakeitAlkheirEntities").Attribute("connectionString").Value;
                string providerConnection = configured;
                if ((string)configuration.Root.Element("connectionStrings").Elements("add").Single(e => (string)e.Attribute("name") == "BarakeitAlkheirEntities").Attribute("providerName") == "System.Data.EntityClient") {
                    var legacy = new System.Data.Common.DbConnectionStringBuilder { ConnectionString = configured };
                    providerConnection = (string)legacy["provider connection string"];
                }
                master = new SqlConnectionStringBuilder(providerConnection) { InitialCatalog = "master", ConnectTimeout = 5 };
                string name = "BarakatLicenceTests_" + Guid.NewGuid().ToString("N");
                using (var connection = new SqlConnection(master.ConnectionString)) {
                    connection.Open();
                    using (var command = new SqlCommand("CREATE DATABASE [" + name + "]", connection)) command.ExecuteNonQuery();
                }
                createdDatabase = name;
                provider = new SqlConnectionStringBuilder(master.ConnectionString) { InitialCatalog = name }.ConnectionString;
                entity = provider;
                using (var db = Db()) {
                    var context = ((System.Data.Entity.Infrastructure.IObjectContextAdapter)db).ObjectContext;
                    File.WriteAllText(args[1], context.CreateDatabaseScript());
                }
#if INTERACTIVE
                // Keep manual UI testing in a fresh process without prior Telerik form disposal.
                CreateFixture(args[1]);
                int original = workflow.SaveRental(-1, 1, 1, "ORIGINAL", new DateTime(2025, 1, 31), 2, 1, 100m, null);
                Pay(original); Pay(original); workflow.CloseRental(original);
                workflow.SaveRental(-1, 1, 1, "REPLACEMENT", new DateTime(2025, 5, 1), 2, 1, 200m, null);
                FormChecks(args[2], 0, 0, true);
#else
                Integration(args[1], args[2], args[3]);
#endif
            }
#if INTERACTIVE
            Console.WriteLine("Interactive synthetic test session ended.");
#else
            Console.WriteLine("PASS: " + assertions + " assertions" + (createdDatabase == null ? " (rules and date controls; no database)" : " (rules, disposable SQL database, concurrent writes and form smoke checks)"));
#endif
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.ToString()); return 1; }
        finally {
            SqlConnection.ClearAllPools();
            if (createdDatabase != null) {
                using (var connection = new SqlConnection(master.ConnectionString)) {
                    connection.Open();
                    using (var command = new SqlCommand("ALTER DATABASE [" + createdDatabase + "] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [" + createdDatabase + "]", connection)) command.ExecuteNonQuery();
                }
                Console.WriteLine("Disposable test database removed.");
            }
        }
    }
}

public sealed class LicenceRentalFormSmoke : MarshalByRefObject
{
    internal static void RegisterTelerikLicense()
    {
        // Hosted AppDomains do not have the normal entry-assembly licensing context.
        // Register only the evidence generated by Telerik's official build task.
        var evidence = typeof(LicenceRentalFormSmoke).Assembly
            .GetCustomAttributes(typeof(Telerik.Licensing.EvidenceAttribute), false)
            .Cast<Telerik.Licensing.EvidenceAttribute>().ToArray();
        if (evidence.Length == 0)
            throw new InvalidOperationException("Build this test host using Run-LicenceRentalTests.ps1 so Telerik licensing is included.");
        foreach (var attribute in evidence)
            Telerik.Licensing.TelerikLicensing.Register(attribute.Value);
    }
    public void RunInteractive()
    {
        RegisterTelerikLicense();
        MainClass.userID = 1; MainClass.userGroupID = 1; MainClass.isSuperUser = true;
        AppDateFormat.ApplyToCurrentThread();
        System.Windows.Forms.Application.EnableVisualStyles();
        using (var form = new frmLicenseMainPage()) {
            form.Text = "Licence QA - SYNTHETIC TEST DATABASE";
            System.Windows.Forms.Application.Run(form);
        }
    }

    private static void ShowOffscreen(System.Windows.Forms.Form form)
    {
        form.ShowInTaskbar = false;
        form.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
        form.Location = new System.Drawing.Point(-20000, -20000);
        form.Show();
        WaitForLoad(form);
    }
    private static void WaitForLoad(System.Windows.Forms.Form form)
    {
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        do {
            System.Windows.Forms.Application.DoEvents();
            if (timeout.Elapsed > TimeSpan.FromSeconds(30))
                throw new TimeoutException("Form loading did not finish: " + form.Name);
            Thread.Sleep(10);
        } while (form.Controls.ContainsKey("LoadingStatus"));
    }
    private static object Field(object form, string name) { return form.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form); }
    private static void Call(object form, string name, Type[] types, params object[] args) {
        form.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic, null, types, null).Invoke(form, args);
    }
    private static void Click(object form, string name) { Call(form, name, new[] { typeof(object), typeof(EventArgs) }, form, EventArgs.Empty); }

    private static void PickerChecks()
    {
        foreach (bool keyboard in new[] { false, true })
        using (var form = new BarakalAlkheir.Sponsor.frmfindLicences(false, false)) {
            ShowOffscreen(form);
            var filter = (System.Windows.Forms.Control)Field(form, "txtlicenseLinkCode");
            filter.Text = "NO-MATCH"; // Fixture link codes are null.
            var key = new System.Windows.Forms.KeyEventArgs(System.Windows.Forms.Keys.Enter);
            Call(form, "GView_KeyDown", new[] { typeof(object), typeof(System.Windows.Forms.KeyEventArgs) }, form, key);
            if (form.found || form.IsDisposed || !key.SuppressKeyPress) throw new Exception("Empty licence selection must stay open.");
            filter.Text = "";
            var grid = (Telerik.WinControls.UI.RadGridView)Field(form, "GView");
            if (grid.Rows.Count == 0) throw new Exception("Licence picker fixture missing.");
            grid.CurrentRow = grid.Rows[0];
            if (keyboard) {
                grid.CurrentRow.Cells[2].Value = "LINK-TEST";
                Call(form, "GView_KeyDown", new[] { typeof(object), typeof(System.Windows.Forms.KeyEventArgs) }, form,
                    new System.Windows.Forms.KeyEventArgs(System.Windows.Forms.Keys.Enter));
            } else Click(form, "btnOK_Click");
            if (!form.found || form.licID <= 0 || form.licenseLinkCode != (keyboard ? "LINK-TEST" : ""))
                throw new Exception("Licence picker lost selection or returned the wrong link code.");
        }
        using (var form = new BarakalAlkheir.Sponsor.frmfindLicences1(true, true)) {
            ShowOffscreen(form);
            var filter = (System.Windows.Forms.Control)Field(form, "txtlicensecivilID");
            filter.Text = "NO-MATCH";
            Click(form, "btnOK_Click");
            if (form.found || form.IsDisposed) throw new Exception("Empty active-rental selection must stay open.");
            filter.Text = "";
            Click(form, "btnOK_Click");
            if (!form.found || form.licID <= 0) throw new Exception("Active rental picker failed.");
        }
        using (var form = new BarakalAlkheir.Definitions.frmFindCustomers()) {
            ShowOffscreen(form);
            var filter = (System.Windows.Forms.Control)Field(form, "txtcustomer_CivilID");
            filter.Text = "NO-MATCH";
            Call(form, "GView_KeyDown", new[] { typeof(object), typeof(System.Windows.Forms.KeyEventArgs) }, form,
                new System.Windows.Forms.KeyEventArgs(System.Windows.Forms.Keys.Enter));
            if (form.found || form.IsDisposed) throw new Exception("Empty customer selection must stay open.");
            filter.Text = "";
            Click(form, "btnOK_Click");
            if (!form.found || form.cID <= 0 || form.cName != "Test customer") throw new Exception("Customer picker failed.");
        }
        Console.WriteLine("PASS: licence/customer picker null fields, empty results, OK and Enter paths.");
    }
    public bool Run(int receiptId, int rentalId, string output)
    {
        return RunOnUiThread(() => RunForms(receiptId, rentalId, output));
    }

    private static bool RunOnUiThread(Func<bool> checks)
    {
        // Each AppDomain needs its own STA loop. DoEvents alone uninstalls the
        // synchronization context and ExitThread posts WM_QUIT to the calling thread.
        bool passed = false;
        Exception failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                System.Windows.Forms.Control.CheckForIllegalCrossThreadCalls = true;
                RegisterTelerikLicense();
                MainClass.userID = 1; MainClass.userGroupID = 1; MainClass.isSuperUser = true;
                System.Windows.Forms.Application.EnableVisualStyles();
                EventHandler run = null;
                run = (s, e) =>
                {
                    System.Windows.Forms.Application.Idle -= run;
                    try { passed = checks(); }
                    catch (Exception ex) { failure = ex; }
                    finally { System.Windows.Forms.Application.ExitThread(); }
                };
                System.Windows.Forms.Application.Idle += run;
                System.Windows.Forms.Application.Run();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Exception("Payment form checks failed.", failure);
        return passed;
    }

    private static bool RunForms(int receiptId, int rentalId, string output)
    {
        PickerChecks();
        PaymentSearchChecks(receiptId);
        using (var form = new frmRentLicensePayment()) {
            ShowOffscreen(form);
            var history = (Telerik.WinControls.UI.RadGridView)Field(form, "history");
            var add = (System.Windows.Forms.Button)Field(form, "btnAdd");
            var edit = (System.Windows.Forms.Button)Field(form, "btnEdit");
            var delete = (System.Windows.Forms.Button)Field(form, "btnDelete");
            if (history.Rows.Count != 0 || add.Enabled) throw new Exception("Payment screen must start empty.");
            var closed = PaymentContract.Load(-1, receiptId);
            Call(form, "BindContract", new[] { typeof(PaymentContract), typeof(int) }, closed, receiptId);
            if (closed.Id != rentalId || ((System.Windows.Forms.Control)Field(form, "txtrentLicenseNo")).Text != "ORIGINAL" ||
                add.Enabled || edit.Enabled || delete.Enabled) throw new Exception("Closed contract was replaced or editable.");
            var collectorLabel = (System.Windows.Forms.Label)Field(form, "collector");
            if (!collectorLabel.Visible || !collectorLabel.Text.Contains("Test collector") || collectorLabel.Width < 80)
                throw new Exception("Collector missing from historical receipt.");
            var old = closed.Details.Single(d => d.rentLicencesDetailsID == receiptId);
            old.rentLicPay_PaymentDate = null;
            using (var popup = new PaymentDialog(closed, old, false, -1))
            {
                var date = (System.Windows.Forms.DateTimePicker)Field(popup, "txtrentLicPay_PaymentDate");
                if (date.Checked || !string.IsNullOrWhiteSpace(date.Text)) throw new Exception("Unknown receipt date must remain blank.");
            }
            var search = (System.Windows.Forms.Control)Field(form, "search");
            var licenceFilter = (System.Windows.Forms.Control)Field(form, "licenceFilter");
            licenceFilter.Text = "TEST-1";
            search.Text = "TEST-1";
            Click(form, "SearchClick");
            WaitForLoad(form);
            var active = (PaymentContract)Field(form, "contract");
            if (active == null || active.Number != "REPLACEMENT" || active.Next == null || !add.Enabled ||
                history.CurrentRow.Tag != active.Next) throw new Exception("Active contract/next installment selection failed.");
            var detail = active.Next;
            Call(form, "SetPermissions", new[] { typeof(System.Collections.Generic.List<string>), typeof(bool) },
                new System.Collections.Generic.List<string> { "view" }, false);
            if (add.Visible || edit.Visible || delete.Visible) throw new Exception("Read-only role exposed writes.");
            Call(form, "SetPermissions", new[] { typeof(System.Collections.Generic.List<string>), typeof(bool) },
                new System.Collections.Generic.List<string>(), true);
            DrivePaymentDialog(add, popup =>
            {
                var date = (System.Windows.Forms.DateTimePicker)Field(popup, "txtrentLicPay_PaymentDate");
                if (!date.Checked || date.Value.Date != DateTime.Today) throw new Exception("New receipt must default to today.");
                var save = (System.Windows.Forms.Button)Field(popup, "save");
                save.PerformClick();
                if (popup.DialogResult != System.Windows.Forms.DialogResult.None ||
                    ((System.Windows.Forms.Control)Field(popup, "validation")).Text.Length == 0) throw new Exception("Missing collector accepted.");
                ((Telerik.WinControls.UI.RadDropDownList)Field(popup, "cmbMandoub")).SelectedIndex = 1;
                ((System.Windows.Forms.Control)Field(popup, "txtrentLicPay_VouNo")).Text = "TEST-10426";
                date.Value = new DateTime(2025, 6, 2);
                save.PerformClick();
                if (popup.DialogResult != System.Windows.Forms.DialogResult.OK || popup.CollectorId != 1)
                    throw new Exception("Payment save failed.");
            });
            WaitForLoad(form);
            try
            {
                var saved = (PaymentContract)Field(form, "contract");
                if (saved == null || saved.Id != active.Id || search.Text != "TEST-1" || licenceFilter.Text != "TEST-1" || history.Rows.Count != 2 ||
                    ((RentLicensesDetail)history.CurrentRow.Tag).rentLicencesDetailsID != detail.rentLicencesDetailsID ||
                    !Convert.ToString(history.CurrentRow.Cells["status"].Value).Contains("مدفوع") ||
                    Convert.ToString(history.CurrentRow.Cells["voucher"].Value) != "TEST-10426" ||
                    saved.Next == null || history.Rows[1].Tag != saved.Next ||
                    Convert.ToString(history.Rows[1].Cells["status"].Value) != "القسط التالي" ||
                    !add.Enabled || !edit.Enabled || !delete.Enabled)
                    throw new Exception("Saved receipt and next installment must remain visible on the same contract.");
                Screenshot(form, output, "receipt-after-first.png");
                DrivePaymentDialog(edit, popup =>
                {
                    var date = (System.Windows.Forms.DateTimePicker)Field(popup, "txtrentLicPay_PaymentDate");
                    if (date.Value.Date != new DateTime(2025, 6, 2) || date.CustomFormat != AppDateFormat.PickerFormat)
                        throw new Exception("Receipt date did not survive edit.");
                    ((System.Windows.Forms.Control)Field(popup, "txtrentLicPay_VouNo")).Text = "EDITED";
                    ((System.Windows.Forms.Button)Field(popup, "save")).PerformClick();
                });
                WaitForLoad(form);
                if (PaymentContract.Load(active.Id).Details.First().rentLicPay_VouNo != "EDITED" ||
                    Convert.ToString(history.CurrentRow.Cells["voucher"].Value) != "EDITED") throw new Exception("Edit failed.");
                DrivePaymentDialog(add, popup =>
                {
                    var voucher = (System.Windows.Forms.Control)Field(popup, "txtrentLicPay_VouNo");
                    if (voucher.Text != "" || ((Telerik.WinControls.UI.RadDropDownList)Field(popup, "cmbMandoub")).SelectedIndex != 1 ||
                        ((RentLicensesDetail)Field(popup, "detail")).rentLicencesDetailsID != saved.Next.rentLicencesDetailsID)
                        throw new Exception("Second payment must target the next installment with a fresh receipt.");
                    voucher.Text = "TEST-10427";
                    ((System.Windows.Forms.Button)Field(popup, "save")).PerformClick();
                });
                WaitForLoad(form);
                var complete = (PaymentContract)Field(form, "contract");
                if (complete == null || complete.Id != active.Id || complete.Next != null || add.Enabled ||
                    complete.Details.Any(d => d.rd_isPaid != true) || search.Text != "TEST-1" || licenceFilter.Text != "TEST-1" ||
                    Convert.ToString(history.Rows[0].Cells["voucher"].Value) != "EDITED" ||
                    Convert.ToString(history.CurrentRow.Cells["voucher"].Value) != "TEST-10427")
                    throw new Exception("Second payment failed to refresh the same contract.");
                Console.WriteLine("PASS: two payments on the same contract, saved row selection and fully paid state.");
            }
            finally
            {
                foreach (var paid in PaymentContract.Load(active.Id).Details.Where(d => d.rd_isPaid == true))
                    new LicenseRentalWorkflow().DeletePayment(paid.rentLicencesDetailsID, active.Id, paid.payment_edited_Date);
            }
            if (PaymentContract.Load(active.Id).Next == null) throw new Exception("Deletion did not reopen installment.");

            // Render representative Arabic data without writing the display fixture to the database.
            active.Company = "شركة الأفق للتجارة العامة والمقاولات";
            active.Customer = "سالم أحمد";
            active.Number = "1038";
            active.Licence = "82415";
            active.Details = Enumerable.Range(0, 8).Select(i => new RentLicensesDetail {
                rentLicencesDetailsID = 100 + i, rd_amount = 75, rd_fromDate = new DateTime(2026, 6, 1).AddMonths(i),
                rd_isPaid = i < 6, rentLicPay_VouNo = i < 6 ? (10390 + i).ToString() : null,
                rentLicPay_PaymentDate = i < 6 ? (DateTime?)new DateTime(2026, 6, 10).AddMonths(i) : null }).ToList();
            active.Next = active.Details[6];
            search.Text = "";
            licenceFilter.Text = "82415";
            Call(form, "BindContract", new[] { typeof(PaymentContract), typeof(int) }, active, -1);
            Screenshot(form, output, "receipt-form.png");
            form.Size = form.MinimumSize;
            Screenshot(form, output, "receipt-small.png");
            history.CurrentRow = history.Rows[0];
            if (active.Next != active.Details[6] || !edit.Visible) throw new Exception("Reviewing a row changed the due installment.");
            DrivePaymentDialog(add, popup =>
            {
                var date = (System.Windows.Forms.DateTimePicker)Field(popup, "txtrentLicPay_PaymentDate");
                if (date.Value.Date != DateTime.Today || ((Telerik.WinControls.UI.RadDropDownList)Field(popup, "cmbMandoub")).SelectedIndex != 1)
                    throw new Exception("Next payment defaults failed.");
                ((System.Windows.Forms.Control)Field(popup, "txtrentLicPay_VouNo")).Text = "10426";
                Screenshot(popup, output, "receipt-popup.png");
                ((System.Windows.Forms.Button)popup.CancelButton).PerformClick();
                if (popup.DialogResult != System.Windows.Forms.DialogResult.Cancel) throw new Exception("Popup cancel failed.");
            });
            CheckContractSearch(form, output);
        }
        using (var form = new frmRentALicense()) {
            ShowOffscreen(form);
            Click(form, "btnLast_Click1");
            Click(form, "btnEdit_Click1");
            if (((System.Windows.Forms.Control)Field(form, "txtDateFrom1")).Enabled ||
                !((Telerik.WinControls.UI.RadTextBox)Field(form, "txtRentalAmount1")).ReadOnly) return false;
            ((System.Windows.Forms.NumericUpDown)Field(form, "txtNoOfmonths")).Value = 3;
            if (((System.Windows.Forms.Control)Field(form, "txtDamanAmount1")).Text != "600") return false;
            Click(form, "btnCancel_Click1");
            Click(form, "btnAdd_Click1");
            ((System.Windows.Forms.NumericUpDown)Field(form, "txtNoOfmonths")).Value = 2;
            ((System.Windows.Forms.DateTimePicker)Field(form, "txtDateFrom1")).Value = new DateTime(2025, 1, 31);
            if (((System.Windows.Forms.DateTimePicker)Field(form, "txtTo1")).Value.Date != new DateTime(2025, 3, 30)) return false;
            Click(form, "btnCancel_Click1");
            using (var image = new System.Drawing.Bitmap(form.Width, form.Height)) {
                form.DrawToBitmap(image, new System.Drawing.Rectangle(0, 0, image.Width, image.Height));
                image.Save(Path.Combine(output, "rental-form.png"));
            }
        }
        using (var form = new frmChangeRentingAmount()) {
            form._rentLicenseID = rentalId;
            ShowOffscreen(form);
            Click(form, "btnEdit_Click1");
            if ((string)Field(form, "change1") != "") return false;
        }
        using (var form = new frmPaymentReport()) {
            if (!((System.Windows.Forms.Control)Field(form, "chkShowOldPayment")).Enabled) return false;
        }
        using (var form = new frmRentingPaymentDetails()) {
            ShowOffscreen(form);
            ((Telerik.WinControls.UI.RadDateTimePicker)Field(form, "txtDate")).Value = new DateTime(2025, 1, 1);
            Call(form, "getData", Type.EmptyTypes);
            Call(form, "getSummaryData", Type.EmptyTypes);
            var grid = (System.Windows.Forms.DataGridView)Field(form, "GView");
            if (grid.Rows.Count != 5 || Convert.ToDecimal(grid.Rows[grid.Rows.Count - 1].Cells[18].Value) != 250m) return false;
            using (var image = new System.Drawing.Bitmap(form.Width, form.Height)) {
                form.DrawToBitmap(image, new System.Drawing.Rectangle(0, 0, image.Width, image.Height));
                image.Save(Path.Combine(output, "annual-form.png"));
            }
            ((Telerik.WinControls.UI.RadDateTimePicker)Field(form, "txtDate")).Value = new DateTime(2026, 1, 1);
            Click(form, "btnPrint_Click");
            if (grid.Rows.Count != 4 || Convert.ToDecimal(grid.Rows[grid.Rows.Count - 1].Cells[17].Value) != 0m ||
                Convert.ToDecimal(grid.Rows[grid.Rows.Count - 1].Cells[18].Value) != 0m) return false;
            // Active rentals stay visible without inventing charges in a year with no instalments.
            if (grid.Rows[0].Cells[5].Value != null || grid.Rows[0].Cells[16].Value != null) return false;
            ((Telerik.WinControls.UI.RadDateTimePicker)Field(form, "txtDate")).Value = new DateTime(2025, 1, 1);
            Click(form, "btnPrint_Click");
            if (grid.Rows.Count != 5 || Convert.ToDecimal(grid.Rows[grid.Rows.Count - 1].Cells[18].Value) != 250m) return false;
        }
        return true;
    }

    public bool CalendarPreview(int rentalId)
    {
        return RunOnUiThread(() => CheckCalendarPreview(rentalId));
    }

    private static bool CheckCalendarPreview(int rentalId)
    {
        using (var form = new frmRentALicense())
        {
            ShowOffscreen(form);
            var rentals = (System.Collections.Generic.List<RentLicens>)Field(form, "lstLicense");
            form.GetType().GetField("position1", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, rentals.FindIndex(r => r.rentLicenseID == rentalId));
            Call(form, "bindData1", Type.EmptyTypes);
            Click(form, "btnEdit_Click1");
            var months = (System.Windows.Forms.NumericUpDown)Field(form, "txtNoOfmonths");
            var end = (System.Windows.Forms.DateTimePicker)Field(form, "txtTo1");
            DateTime originalEnd = end.Value;
            months.Value = 5;
            if (end.Value != new DateTime(2026, 2, 28)) return false;
            months.Value = 2;
            if (end.Value != new DateTime(2025, 11, 30)) return false;
            months.Value = 3;
            if (end.Value != originalEnd) return false;
            Click(form, "btnCancel_Click1");
        }
        return true;
    }

    private static void CheckContractSearch(frmRentLicensePayment form, string output)
    {
        using (var db = new BarakeitAlkheirEntities())
        {
            var batch = Enumerable.Range(1, 101).Select(i => new RentLicens
            {
                customerID = 1, rentLicenseNo = "BATCH-" + i, rentLicense_active = true,
                CompanyLicence = new CompanyLicence
                {
                    licenseNo = "NUMBER-" + i, commercialName = "Company-" + i, isActive = true, isMainLicences = false,
                    licenseAutomatedNumber = "AUTO-" + i, licenseLinkCode = "LINK-" + i,
                    licenseUniqueNo = "UNIQUE-" + i, licensecivilID = "CIVIL-" + i,
                    Mohafaza = "Province", Mantaqa = "Area-" + i
                }
            }).ToList();
            db.RentLicenses.AddRange(batch);
            db.SaveChanges();
            try
            {
                foreach (string term in new[] { "NUMBER-101", "Company-101", "AUTO-101", "LINK-101", "UNIQUE-101", "CIVIL-101", "BATCH-101", "Test customer" })
                    if (PaymentContract.Search(new PaymentSearch { Term = term, Governorate = "Province", Area = "Area-101" }).Single().Id != batch.Last().rentLicenseID ||
                        PaymentContract.Search(new PaymentSearch { Term = term, Governorate = "Missing" }).Count != 0)
                        throw new Exception("Contract search failed for " + term);
                var search = (System.Windows.Forms.Control)Field(form, "search");
                var results = (Telerik.WinControls.UI.RadGridView)Field(form, "results");
                var clear = (System.Windows.Forms.Button)Field(form, "clearFilters");
                clear.PerformClick();
                foreach (var filter in new[] { "licenceFilter", "companyFilter", "linkFilter", "civilFilter", "automatedFilter" })
                {
                    var input = (System.Windows.Forms.Control)Field(form, filter);
                    if (!input.Visible || input.Width < 75 || input.Height < 22) throw new Exception("Missing visible filter: " + filter);
                    input.Text = " 101 ";
                    Click(form, "SearchClick");
                    WaitForLoad(form);
                    var match = (PaymentContract)Field(form, "contract");
                    if (match == null || match.Id != batch.Last().rentLicenseID) throw new Exception("Individual field search failed: " + filter);
                    input.Text = "BATCH-101";
                    Click(form, "SearchClick");
                    WaitForLoad(form);
                    if (Field(form, "contract") != null || results.Rows.Count > 0) throw new Exception("Field incorrectly searched contract number: " + filter);
                    clear.PerformClick();
                }
                ((System.Windows.Forms.Button)Field(form, "btnFindLicenses")).PerformClick();
                WaitForLoad(form);
                ((System.Windows.Forms.Control)Field(form, "companyFilter")).Text = "Company-10";
                ((System.Windows.Forms.Control)Field(form, "civilFilter")).Text = "CIVIL-101";
                var unified = (System.Windows.Forms.Control)Field(form, "unifiedFilter");
                if (!unified.Visible || unified.Height < 22 || unified.Height > 1.5 * ((System.Windows.Forms.Control)Field(form, "civilFilter")).Height)
                    throw new Exception("Advanced filter row is not compact or visible.");
                unified.Text = "UNIQUE-100";
                Click(form, "SearchClick");
                WaitForLoad(form);
                if (Field(form, "contract") != null || results.Rows.Count > 0) throw new Exception("Conflicting filters must not match.");
                unified.Text = "UNIQUE-101";
                Click(form, "SearchClick");
                WaitForLoad(form);
                if (((PaymentContract)Field(form, "contract")).Id != batch.Last().rentLicenseID) throw new Exception("Combined filters failed.");
                Screenshot(form, output, "receipt-filters.png");
                clear.PerformClick();
                if (unified.Text != "" || Field(form, "contract") != null) throw new Exception("Clear filters failed.");
                search.Text = "BATCH-";
                Click(form, "SearchClick");
                WaitForLoad(form);
                if (results.Rows.Count != 100 || Field(form, "contract") != null) throw new Exception("Ambiguous search auto-selected a contract.");
                ((System.Windows.Forms.Button)Field(form, "next")).PerformClick();
                WaitForLoad(form);
                if (results.Rows.Count != 1) throw new Exception("Contract search paging failed.");
                ((System.Windows.Forms.Button)Field(form, "btnSelect")).PerformClick();
                WaitForLoad(form);
                if (Field(form, "contract") == null || ((System.Windows.Forms.Button)Field(form, "btnAdd")).Enabled)
                    throw new Exception("Contract without installments should be read-only.");
            }
            finally
            {
                var licences = batch.Select(r => r.CompanyLicence).ToList();
                db.RentLicenses.RemoveRange(batch);
                db.CompanyLicences.RemoveRange(licences);
                db.SaveChanges();
            }
        }
        Console.WriteLine("PASS: contract search identifiers, names, location filters and 101 matching contracts.");
    }

    private static void DrivePaymentDialog(System.Windows.Forms.Button open, Action<PaymentDialog> exercise)
    {
        Exception failure = null;
        bool opened = false;
        using (var timer = new System.Windows.Forms.Timer { Interval = 50 })
        {
            timer.Tick += (s, e) =>
            {
                var popup = System.Windows.Forms.Application.OpenForms.OfType<PaymentDialog>().FirstOrDefault();
                if (popup == null || !popup.Visible || popup.Controls.ContainsKey("LoadingStatus")) return;
                timer.Stop();
                opened = true;
                try { exercise(popup); }
                catch (Exception ex) { failure = ex; }
                finally { if (popup.DialogResult == System.Windows.Forms.DialogResult.None) popup.Close(); }
            };
            timer.Start();
            open.PerformClick();
        }
        if (!opened || failure != null) throw new Exception("Payment popup interaction failed.", failure);
    }

    private static void Screenshot(System.Windows.Forms.Form form, string output, string file)
    {
        System.Windows.Forms.Application.DoEvents();
        using (var image = new System.Drawing.Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(image, new System.Drawing.Rectangle(0, 0, image.Width, image.Height));
            var offset = form.PointToScreen(System.Drawing.Point.Empty) - (System.Drawing.Size)form.Location;
            using (var client = image.Clone(new System.Drawing.Rectangle(offset, form.ClientSize), image.PixelFormat))
                client.Save(Path.Combine(output, file));
        }
    }

    private static void PaymentSearchChecks(int receiptId)
    {
        using (var db = new BarakeitAlkheirEntities())
        {
            var detail = db.RentLicensesDetails.Single(d => d.rentLicencesDetailsID == receiptId);
            var licence = detail.RentLicens.CompanyLicence;
            string voucher = detail.rentLicPay_VouNo, link = licence.licenseLinkCode;
            try
            {
                detail.rentLicPay_VouNo = null;
                licence.licenseLinkCode = "SEARCH-TEST";
                db.SaveChanges();
                using (var form = new frmfindLicencesPayment())
                {
                    ShowOffscreen(form);
                    var grid = (Telerik.WinControls.UI.RadGridView)Field(form, "GView");
                    var voucherFilter = (System.Windows.Forms.Control)Field(form, "txtVoucherNo");
                    ((System.Windows.Forms.Control)Field(form, "txtlicenseLinkCode")).Text = "SEARCH-TEST";
                    foreach (string filter in new[] { "", null, "NO-MATCH" })
                    {
                        voucherFilter.Text = filter ?? "";
                        Call(form, "SearchPage", new[] { typeof(int) }, 0);
                        WaitForLoad(form);
                        bool found = grid.Rows.Any(r => Convert.ToInt32(r.Tag) == receiptId);
                        if (found != string.IsNullOrEmpty(filter)) throw new Exception("Blank vouchers must be searchable only when the voucher filter is absent.");
                    }
                    detail.rentLicPay_VouNo = "RECEIPT-TEST";
                    db.SaveChanges();
                    voucherFilter.Text = "CEIPT";
                    Call(form, "SearchPage", new[] { typeof(int) }, 0);
                    WaitForLoad(form);
                    var row = grid.Rows.Single(r => Convert.ToInt32(r.Tag) == receiptId);
                    if (Convert.ToString(row.Cells["date"].Value) != AppDateFormat.Format(detail.rentLicPay_PaymentDate.Value) ||
                        Convert.ToString(row.Cells["month"].Value) != PaymentContract.Month(detail.rd_fromDate))
                        throw new Exception("Receipt date or billing month incorrect.");
                }
            }
            finally
            {
                detail.rentLicPay_VouNo = voucher;
                licence.licenseLinkCode = link;
                db.SaveChanges();
            }
        }
        Console.WriteLine("PASS: actual payment search includes null vouchers for empty/null filters and retains substring matching.");
    }
}
