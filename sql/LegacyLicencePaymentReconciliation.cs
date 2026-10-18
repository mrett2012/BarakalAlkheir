using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.IO;
using System.Linq;
using System.Xml;

// Data-only repair for the legacy three-table model. Never run application startup migrations here.
// Packages contain private before-values for both catalogs; keep them outside source control.
public static class LegacyLicencePaymentReconciliation
{
    static readonly string[] Tables = { "RentLicenses", "RentLicensesDetails", "RentLicensesPayment" };
    static readonly string[] Names = { "Rentals", "Details", "Payments" };
    static readonly string[] Keys = { "rentLicenseID", "rentLicencesDetailsID", "rentLicensePaymentID" };
    static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    static string Quote(string name) { Require(!String.IsNullOrWhiteSpace(name) && name.Length <= 128, "Invalid database name."); return "[" + name.Replace("]", "]]") + "]"; }
    static int Id(DataRow r, string column) { return r.IsNull(column) ? -1 : Convert.ToInt32(r[column]); }
    static bool Paid(DataRow r) { return !r.IsNull("rd_isPaid") && Convert.ToBoolean(r["rd_isPaid"]); }
    static decimal Amount(DataRow r, string column) { return r.IsNull(column) ? 0m : Convert.ToDecimal(r[column]); }
    static bool UseInstallmentAmount(DataSet snapshot)
    {
        if (!snapshot.Tables.Contains("Meta") || !snapshot.Tables["Meta"].Columns.Contains("AmountPolicy")) return false;
        Require(snapshot.Tables["Meta"].Rows.Count == 1, "Invalid amount policy metadata.");
        string policy = Convert.ToString(snapshot.Tables["Meta"].Rows[0]["AmountPolicy"]);
        Require(policy == "Receipt" || policy == "Installment", "Unknown amount policy.");
        return policy == "Installment";
    }
    static bool UseCalendarMonths(DataSet snapshot)
    {
        if (!snapshot.Tables.Contains("Meta") || !snapshot.Tables["Meta"].Columns.Contains("MonthPolicy")) return false;
        Require(snapshot.Tables["Meta"].Rows.Count == 1, "Invalid month policy metadata.");
        string policy = Convert.ToString(snapshot.Tables["Meta"].Rows[0]["MonthPolicy"]);
        Require(policy == "LegacyCutoff" || policy == "CalendarMonth" || policy == "ContractOrdinal" || policy == "ReceiptSequence", "Unknown month policy.");
        return policy == "CalendarMonth";
    }
    static bool UseContractOrdinals(DataSet snapshot)
    {
        return snapshot.Tables.Contains("Meta") && snapshot.Tables["Meta"].Columns.Contains("MonthPolicy")
            && Convert.ToString(snapshot.Tables["Meta"].Rows[0]["MonthPolicy"]) == "ContractOrdinal";
    }
    static bool UseReceiptSequence(DataSet snapshot)
    {
        return snapshot.Tables.Contains("Meta") && snapshot.Tables["Meta"].Columns.Contains("MonthPolicy")
            && Convert.ToString(snapshot.Tables["Meta"].Rows[0]["MonthPolicy"]) == "ReceiptSequence";
    }
    static bool NormalizeUnreceiptedMonths(DataSet snapshot)
    {
        if (!snapshot.Tables["Meta"].Columns.Contains("UnreceiptedMonthPolicy")) return false;
        string policy = Convert.ToString(snapshot.Tables["Meta"].Rows[0]["UnreceiptedMonthPolicy"]);
        Require(policy == "Keep" || policy == "StartMonth", "Unknown unreceipted month policy.");
        return policy == "StartMonth";
    }
    static bool ValidMonthlyDates(DataRow detail)
    {
        if (detail.IsNull("rd_fromDate") || detail.IsNull("rd_toDate")) return false;
        DateTime from = (DateTime)detail["rd_fromDate"], to = (DateTime)detail["rd_toDate"];
        return from >= new DateTime(1753, 1, 1) && to >= from && (to.Date - from.Date).TotalDays <= 31;
    }
    static DateTime CalendarStart(DataRow detail)
    {
        DateTime from = (DateTime)detail["rd_fromDate"];
        return new DateTime(from.Year, from.Month, 1);
    }
    static DateTime CalendarEnd(DataRow detail)
    {
        DateTime from = (DateTime)detail["rd_fromDate"];
        return new DateTime(from.Year, from.Month, DateTime.DaysInMonth(from.Year, from.Month));
    }
    static bool NeedsCalendarDates(DataRow detail)
    {
        return ValidMonthlyDates(detail) && ((DateTime)detail["rd_fromDate"] != CalendarStart(detail) || (DateTime)detail["rd_toDate"] != CalendarEnd(detail));
    }
    static Dictionary<int, DateTime> BillingDateCorrections(DataSet snapshot)
    {
        var result = new Dictionary<int, DateTime>();
        if (!snapshot.Tables.Contains("BillingDateCorrections")) return result;
        DataTable corrections = snapshot.Tables["BillingDateCorrections"];
        Require(corrections.Columns.Count == 2 && corrections.Columns.Contains("PaymentId")
            && corrections.Columns["PaymentId"].DataType == typeof(int) && corrections.Columns.Contains("NewForDate")
            && corrections.Columns["NewForDate"].DataType == typeof(DateTime), "Invalid billing date correction metadata.");
        foreach (DataRow row in corrections.Rows)
        {
            Require(!row.IsNull("PaymentId") && !row.IsNull("NewForDate") && Id(row, "PaymentId") > 0, "Invalid billing date correction.");
            DateTime date = (DateTime)row["NewForDate"];
            Require(date >= new DateTime(1753, 1, 1), "Billing date is outside the SQL datetime range.");
            result.Add(Id(row, "PaymentId"), date);
        }
        return result;
    }
    static string MonthKey(DataRow r, bool detail, DateTime? correctedDate = null)
    {
        string column = detail ? "rd_fromDate" : "rentLicPay_ForDate";
        if ((!correctedDate.HasValue && r.IsNull(column)) || Id(r, "rentLicenseID") <= 0) return null;
        DateTime date = correctedDate.HasValue ? correctedDate.Value : (DateTime)r[column];
        if (detail && date.Day > 10) { if (date.Year == 9999 && date.Month == 12) return null; date = date.AddMonths(1); }
        return Id(r, "rentLicenseID") + ":" + date.Year + ":" + date.Month;
    }
    static bool SameRow(DataRow a, DataRow b)
    {
        if (a == null || b == null || a.Table.Columns.Count != b.Table.Columns.Count) return false;
        return a.Table.Columns.Cast<DataColumn>().All(c => b.Table.Columns.Contains(c.ColumnName)
            && c.DataType == b.Table.Columns[c.ColumnName].DataType && Object.Equals(a[c.ColumnName], b[c.ColumnName]));
    }
    static Dictionary<int, DataRow> ById(DataTable table, string key) { return table.Rows.Cast<DataRow>().ToDictionary(r => Id(r, key)); }
    static bool SameTable(DataTable a, DataTable b, string key)
    {
        if (a.Columns.Count != b.Columns.Count || a.Rows.Count != b.Rows.Count) return false;
        if (a.Columns.Cast<DataColumn>().Any(c => !b.Columns.Contains(c.ColumnName) || c.DataType != b.Columns[c.ColumnName].DataType)) return false;
        var rows = ById(b, key);
        return a.Rows.Cast<DataRow>().All(r => rows.ContainsKey(Id(r, key)) && SameRow(r, rows[Id(r, key)]));
    }
    static bool SameSnapshot(DataSet a, DataSet b)
    {
        foreach (string prefix in new[] { "Source", "Target" })
            for (int i = 0; i < Names.Length; i++)
                if (!SameTable(a.Tables[prefix + Names[i]], b.Tables[prefix + Names[i]], Keys[i])) return false;
        return true;
    }
    static DataSet Capture(SqlConnection connection, string source, SqlTransaction transaction)
    {
        Require(!String.Equals(source, connection.Database, StringComparison.OrdinalIgnoreCase), "Source and target must be different databases.");
        var result = new DataSet("LegacyLicenceReconciliation");
        foreach (string prefix in new[] { "Source", "Target" })
            for (int i = 0; i < Tables.Length; i++)
            {
                string location = prefix == "Source" ? Quote(source) + ".dbo." : "dbo.";
                string hint = transaction == null ? "" : (prefix == "Source" ? " WITH (TABLOCK,HOLDLOCK)" : " WITH (TABLOCKX,HOLDLOCK)");
                using (var command = new SqlCommand("SELECT * FROM " + location + Quote(Tables[i]) + hint + " ORDER BY " + Quote(Keys[i]), connection, transaction))
                using (var adapter = new SqlDataAdapter(command))
                {
                    command.CommandTimeout = 120;
                    var table = new DataTable(prefix + Names[i]); adapter.Fill(table); result.Tables.Add(table);
                }
            }
        Require(!result.Tables["TargetDetails"].Columns.Contains("legacyPaymentID"), "This tool requires the legacy schema, before receipt consolidation.");
        return result;
    }
    public static DataTable Plan(DataSet snapshot)
    {
        bool useInstallmentAmount = UseInstallmentAmount(snapshot);
        bool calendarMonth = UseCalendarMonths(snapshot);
        bool receiptSequence = UseReceiptSequence(snapshot);
        if (snapshot.Tables.Contains("Meta"))
            Require(receiptSequence || !new[] { "SequenceRentalId", "SequenceFromMonth", "SequenceFirstPaymentIds" }
                .Any(c => snapshot.Tables["Meta"].Columns.Contains(c)), "Receipt-sequence metadata requires its explicit policy.");
        var dateCorrections = BillingDateCorrections(snapshot);
        bool correctDates = dateCorrections.Count > 0;
        var plan = new DataTable("Plan");
        plan.Columns.Add("PaymentId", typeof(int)); plan.Columns.Add("OldDetailId", typeof(int));
        plan.Columns.Add("NewDetailId", typeof(int)); plan.Columns.Add("Reason", typeof(string));
        if (useInstallmentAmount) { plan.Columns.Add("OldAmount", typeof(float)); plan.Columns.Add("NewAmount", typeof(float)); }
        if (correctDates || receiptSequence) { plan.Columns.Add("OldForDate", typeof(DateTime)); plan.Columns.Add("NewForDate", typeof(DateTime)); }
        if (receiptSequence)
        {
            SequenceRepairs(snapshot, plan);
            return plan;
        }
        if (UseContractOrdinals(snapshot))
        {
            Require(!correctDates && !useInstallmentAmount, "Contract reconstruction changes only dates and links; apply other corrections separately.");
            ContractRepairs(snapshot, plan);
            return plan;
        }
        if (calendarMonth)
        {
            Require(!correctDates, "Apply confirmed receipt-date corrections separately before normalizing installment periods.");
            return plan; // Calendar normalization never writes a receipt, amount, link or paid flag.
        }
        var sourcePayments = ById(snapshot.Tables["SourcePayments"], Keys[2]);
        var sourceDetails = ById(snapshot.Tables["SourceDetails"], Keys[1]);
        var sourceRentals = ById(snapshot.Tables["SourceRentals"], Keys[0]);
        var rentals = ById(snapshot.Tables["TargetRentals"], Keys[0]);
        var details = ById(snapshot.Tables["TargetDetails"], Keys[1]);
        var payments = snapshot.Tables["TargetPayments"].Rows.Cast<DataRow>().ToArray();
        Func<DataRow, string> paymentMonth = r => MonthKey(r, false, dateCorrections.ContainsKey(Id(r, Keys[2])) ? (DateTime?)dateCorrections[Id(r, Keys[2])] : null);
        var paymentMonths = payments.Where(r => paymentMonth(r) != null).GroupBy(paymentMonth).ToDictionary(g => g.Key, g => g.ToArray());
        var detailMonths = details.Values.Where(r => MonthKey(r, true) != null).GroupBy(r => MonthKey(r, true)).ToDictionary(g => g.Key, g => g.ToArray());
        var candidates = new Dictionary<int, int>();
        foreach (DataRow payment in payments)
        {
            int paymentId = Id(payment, Keys[2]), rental = Id(payment, Keys[0]);
            string month = paymentMonth(payment);
            if (month == null || paymentMonths[month].Length != 1 || !detailMonths.ContainsKey(month) || detailMonths[month].Length != 1) continue;
            DataRow detail = detailMonths[month][0]; int detailId = Id(detail, Keys[1]);
            bool amountsEqual = Object.Equals(payment["rentLicPay_Amount"], detail["rd_amount"]);
            if ((Id(payment, Keys[1]) == detailId && (!useInstallmentAmount || amountsEqual) && !dateCorrections.ContainsKey(paymentId)) || !Paid(detail) || Amount(detail, "rd_amount") <= 0) continue;
            if (!useInstallmentAmount && !amountsEqual) continue;
            // The approved amount policy concerns historical positive receipts for fully paid
            // installments. Null/nonpositive cash entries may represent refunds or incomplete data.
            if (useInstallmentAmount && Amount(payment, "rentLicPay_Amount") <= 0) continue;
            if (!sourcePayments.ContainsKey(paymentId) || !SameRow(payment, sourcePayments[paymentId])
                || !sourceDetails.ContainsKey(detailId) || !SameRow(detail, sourceDetails[detailId])) continue;
            if (!rentals.ContainsKey(rental) || !sourceRentals.ContainsKey(rental)) continue;
            if (new[] { "customerID", "companyLicencesID", "licencesShopID" }.Any(c => !Object.Equals(rentals[rental][c], sourceRentals[rental][c]))) continue;
            candidates.Add(paymentId, detailId);
        }
        // Evaluate the complete final mapping, including new/edited/ambiguous receipts.
        // Repeat because retaining one blocked receipt can block an earlier member of a chain.
        bool changed;
        do
        {
            var blocked = new HashSet<int>();
            var finalGroups = payments.Where(p => candidates.ContainsKey(Id(p, Keys[2])) || Id(p, Keys[1]) > 0)
                .GroupBy(p => candidates.ContainsKey(Id(p, Keys[2])) ? candidates[Id(p, Keys[2])] : Id(p, Keys[1]));
            foreach (var group in finalGroups.Where(g => g.Count() > 1))
                foreach (DataRow p in group) if (candidates.ContainsKey(Id(p, Keys[2]))) blocked.Add(Id(p, Keys[2]));
            // Older reports use receipt links, not the paid flag. A repair must not make another
            // previously covered paid installment appear unpaid by removing its only evidence.
            var originalTotals = new Dictionary<int, decimal>(); var finalTotals = new Dictionary<int, decimal>();
            foreach (DataRow p in payments)
            {
                int originalId = Id(p, Keys[1]); int finalId = candidates.ContainsKey(Id(p, Keys[2])) ? candidates[Id(p, Keys[2])] : originalId;
                decimal amount = Amount(p, "rentLicPay_Amount");
                decimal finalAmount = useInstallmentAmount && candidates.ContainsKey(Id(p, Keys[2])) ? Amount(details[finalId], "rd_amount") : amount;
                if (details.ContainsKey(originalId) && Id(details[originalId], Keys[0]) == Id(p, Keys[0]))
                    originalTotals[originalId] = (originalTotals.ContainsKey(originalId) ? originalTotals[originalId] : 0m) + amount;
                if (details.ContainsKey(finalId) && Id(details[finalId], Keys[0]) == Id(p, Keys[0]))
                    finalTotals[finalId] = (finalTotals.ContainsKey(finalId) ? finalTotals[finalId] : 0m) + finalAmount;
            }
            var uncovered = new HashSet<int>(details.Keys.Where(id => Amount(details[id], "rd_amount") > 0
                && Math.Max(0m, Amount(details[id], "rd_amount") - (finalTotals.ContainsKey(id) ? finalTotals[id] : 0m))
                > Math.Max(0m, Amount(details[id], "rd_amount") - (originalTotals.ContainsKey(id) ? originalTotals[id] : 0m))));
            foreach (DataRow p in payments)
                if (candidates.ContainsKey(Id(p, Keys[2])) && uncovered.Contains(Id(p, Keys[1]))) blocked.Add(Id(p, Keys[2]));
            changed = blocked.Count > 0;
            foreach (int id in blocked) candidates.Remove(id);
        } while (changed);
        Require(dateCorrections.Keys.All(candidates.ContainsKey), "A confirmed billing date correction is blocked by unchanged-record, uniqueness, paid-state, collision, or report-balance checks; no partial correction is allowed.");
        foreach (DataRow p in payments.OrderBy(p => Id(p, Keys[2])))
            if (candidates.ContainsKey(Id(p, Keys[2])))
            {
                int destination = candidates[Id(p, Keys[2])];
                if (useInstallmentAmount)
                    plan.Rows.Add(Id(p, Keys[2]), p[Keys[1]], destination, "User-approved installment amount; unchanged B4 receipt and paid installment; unique rental/billing month; no final collision or increased report balance.", p["rentLicPay_Amount"], details[destination]["rd_amount"]);
                else
                    plan.Rows.Add(Id(p, Keys[2]), p[Keys[1]], destination, "Unchanged B4 receipt and paid installment; unique rental/billing month/amount; no final collision or new unpaid report balance.");
                if (correctDates)
                {
                    DataRow row = plan.Rows[plan.Rows.Count - 1];
                    row["OldForDate"] = p["rentLicPay_ForDate"];
                    row["NewForDate"] = dateCorrections.ContainsKey(Id(p, Keys[2])) ? (object)dateCorrections[Id(p, Keys[2])] : p["rentLicPay_ForDate"];
                    if (dateCorrections.ContainsKey(Id(p, Keys[2]))) row["Reason"] = "User-confirmed billing month. " + row["Reason"];
                }
            }
        return plan;
    }
    static DataTable NewDatePlan()
    {
        var result = new DataTable("DetailDatePlan");
        result.Columns.Add("DetailId", typeof(int));
        foreach (string name in new[] { "OldFromDate", "OldToDate", "NewFromDate", "NewToDate" }) result.Columns.Add(name, typeof(DateTime));
        result.Columns.Add("RentalId", typeof(int)); result.Columns.Add("PaymentId", typeof(int)); result.Columns.Add("Basis", typeof(string));
        return result;
    }
    static DataTable NewPaidFlagPlan()
    {
        var result = new DataTable("PaidFlagPlan");
        result.Columns.Add("DetailId", typeof(int)); result.Columns.Add("OldIsPaid", typeof(bool)); result.Columns.Add("NewIsPaid", typeof(bool));
        result.Columns.Add("RentalId", typeof(int)); result.Columns.Add("PaymentId", typeof(int)); result.Columns.Add("Reason", typeof(string));
        return result;
    }
    static DataTable SequenceRepairs(DataSet snapshot, DataTable plan)
    {
        var flags = NewPaidFlagPlan();
        Require(UseReceiptSequence(snapshot) && snapshot.Tables["Meta"].Rows.Count == 1, "Explicit receipt-sequence policy required.");
        DataRow meta = snapshot.Tables["Meta"].Rows[0];
        Require(!UseInstallmentAmount(snapshot) && !snapshot.Tables.Contains("BillingDateCorrections")
            && !meta.Table.Columns.Contains("ContractRentalId") && !meta.Table.Columns.Contains("UnreceiptedMonthPolicy"),
            "Receipt sequencing must be reviewed separately from other correction policies.");
        Require(meta.Table.Columns.Contains("SequenceRentalId") && meta.Table.Columns["SequenceRentalId"].DataType == typeof(int)
            && meta.Table.Columns.Contains("SequenceFromMonth") && meta.Table.Columns["SequenceFromMonth"].DataType == typeof(DateTime)
            && meta.Table.Columns.Contains("SequenceFirstPaymentIds") && meta.Table.Columns["SequenceFirstPaymentIds"].DataType == typeof(string)
            && !meta.IsNull("SequenceRentalId") && !meta.IsNull("SequenceFromMonth") && !meta.IsNull("SequenceFirstPaymentIds"), "Invalid receipt-sequence metadata.");
        int rentalId = (int)meta["SequenceRentalId"];
        DateTime firstMonth = (DateTime)meta["SequenceFromMonth"];
        Require(firstMonth >= new DateTime(1753, 1, 1) && firstMonth.Day == 1 && firstMonth.TimeOfDay == TimeSpan.Zero,
            "The reviewed sequence must start at a valid calendar month.");
        var head = new List<int>();
        foreach (string value in ((string)meta["SequenceFirstPaymentIds"]).Split(','))
        {
            int id;
            Require(Int32.TryParse(value, out id) && id > 0 && !head.Contains(id), "Sequence anchors must be distinct positive receipt IDs.");
            head.Add(id);
        }
        Require(String.Join(",", head.Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture))) == (string)meta["SequenceFirstPaymentIds"],
            "Sequence anchor metadata must retain its reviewed order.");
        var sourceRentals = ById(snapshot.Tables["SourceRentals"], Keys[0]);
        var rentals = ById(snapshot.Tables["TargetRentals"], Keys[0]);
        Require(rentalId > 0 && rentals.ContainsKey(rentalId) && sourceRentals.ContainsKey(rentalId), "Reviewed rental must exist in both catalogs.");
        Require(new[] { "customerID", "companyLicencesID", "licencesShopID", "rentLicense_from", "rentLicense_to" }
            .All(c => Object.Equals(rentals[rentalId][c], sourceRentals[rentalId][c])), "Rental identity or contract dates changed since B4.");
        DataRow rental = rentals[rentalId];
        Require(!rental.IsNull("rentLicense_from") && !rental.IsNull("rentLicense_to")
            && (DateTime)rental["rentLicense_from"] >= new DateTime(1753, 1, 1)
            && (DateTime)rental["rentLicense_to"] >= (DateTime)rental["rentLicense_from"], "Valid unchanged contract bounds are required for receipt sequencing.");
        DateTime contractFrom = (DateTime)rental["rentLicense_from"], contractTo = (DateTime)rental["rentLicense_to"];
        DateTime firstContractMonth = new DateTime(contractFrom.Year, contractFrom.Month, 1);
        DateTime lastContractMonth = new DateTime(contractTo.Year, contractTo.Month, 1);
        var payments = snapshot.Tables["TargetPayments"].Rows.Cast<DataRow>().ToArray();
        var rentalPayments = payments.Where(p => Id(p, Keys[0]) == rentalId).ToArray();
        Require(rentalPayments.All(p => !p.IsNull("rentLicPay_ForDate") && (DateTime)p["rentLicPay_ForDate"] >= new DateTime(1753, 1, 1)),
            "Every rental receipt needs a valid billing date to establish the sequence boundary.");
        var receipts = rentalPayments.Where(p => (DateTime)p["rentLicPay_ForDate"] >= firstMonth).ToArray();
        Require(receipts.Length >= head.Count && receipts.Length <= 1000 && receipts.Length > 0,
            "A bounded nonempty receipt sequence is required.");
        var sourcePayments = ById(snapshot.Tables["SourcePayments"], Keys[2]);
        Require(receipts.All(p => sourcePayments.ContainsKey(Id(p, Keys[2])) && SameRow(p, sourcePayments[Id(p, Keys[2])])),
            "New or edited client receipts must not be resequenced.");
        Require(receipts.All(p => !p.IsNull("rentLicPay_PaymentDate") && (DateTime)p["rentLicPay_PaymentDate"] >= new DateTime(1753, 1, 1)
            && Amount(p, "rentLicPay_Amount") > 0), "Every sequenced receipt needs a positive amount and valid actual cash date.");
        var byPayment = receipts.ToDictionary(p => Id(p, Keys[2]));
        Require(head.All(byPayment.ContainsKey), "An anchor is missing, belongs to another rental, or precedes the reviewed sequence boundary.");
        receipts = head.Select(id => byPayment[id]).Concat(receipts.Where(p => !head.Contains(Id(p, Keys[2])))
            .OrderBy(p => (DateTime)p["rentLicPay_PaymentDate"]).ThenBy(p => (DateTime)p["rentLicPay_ForDate"])
            .ThenBy(p => p.IsNull("added_Date") ? DateTime.MinValue : (DateTime)p["added_Date"]).ThenBy(p => Id(p, Keys[2]))).ToArray();
        Require(firstMonth.Year * 12 + firstMonth.Month - 1 + receipts.Length < 10000 * 12, "Receipt sequence exceeds the supported date range.");
        var details = ById(snapshot.Tables["TargetDetails"], Keys[1]);
        var sourceDetails = ById(snapshot.Tables["SourceDetails"], Keys[1]);
        var months = details.Values.Where(d => Id(d, Keys[0]) == rentalId && !d.IsNull("rd_fromDate"))
            .GroupBy(CalendarStart).ToDictionary(g => g.Key, g => g.ToArray());
        var finalLinks = new Dictionary<int, int>();
        var finalDates = new Dictionary<int, DateTime>();
        bool changed = false;
        for (int index = 0; index < receipts.Length; index++)
        {
            DateTime month = firstMonth.AddMonths(index);
            Require(month >= firstContractMonth && month <= lastContractMonth, "An assigned receipt month lies outside the unchanged contract month span.");
            Require(months.ContainsKey(month) && months[month].Length == 1, "Each sequenced month needs exactly one installment.");
            DataRow detail = months[month][0], receipt = receipts[index];
            int detailId = Id(detail, Keys[1]), paymentId = Id(receipt, Keys[2]);
            Require(ValidMonthlyDates(detail) && !NeedsCalendarDates(detail) && !detail.IsNull("rd_isPaid")
                && Amount(detail, "rd_amount") > 0 && Object.Equals(detail["rd_amount"], receipt["rentLicPay_Amount"]),
                "Sequenced installments must be valid full calendar months with exact positive receipt amounts and known paid flags.");
            Require(sourceDetails.ContainsKey(detailId) && SameRow(detail, sourceDetails[detailId]), "New or edited installment destinations must not be rewritten.");
            DateTime oldDate = (DateTime)receipt["rentLicPay_ForDate"];
            DateTime newDate = oldDate.AddMonths((month.Year - oldDate.Year) * 12 + month.Month - oldDate.Month);
            finalLinks.Add(paymentId, detailId); finalDates.Add(paymentId, newDate);
            if (!Paid(detail)) flags.Rows.Add(detailId, false, true, rentalId, paymentId,
                "Explicitly approved receipt sequence covers this exact positive installment; only false-to-true paid state is permitted.");
            changed |= Id(receipt, Keys[1]) != detailId || oldDate != newDate || !Paid(detail);
            if (plan != null) plan.Rows.Add(paymentId, receipt[Keys[1]], detailId,
                "Explicitly approved receipt sequence: ordered anchors, then actual cash date/old billing date/added date/receipt ID; exact amount and unchanged B4 evidence.", oldDate, newDate);
        }
        Require(changed, "The reviewed receipt sequence already matches its installments; no correction is required.");
        Require(rentalPayments.Select(p => {
            DateTime date = finalDates.ContainsKey(Id(p, Keys[2])) ? finalDates[Id(p, Keys[2])] : (DateTime)p["rentLicPay_ForDate"];
            return new DateTime(date.Year, date.Month, 1);
        }).Distinct().Count() == rentalPayments.Length, "The final rental receipt months are not unique.");
        var originalTotals = new Dictionary<int, decimal>(); var finalTotals = new Dictionary<int, decimal>();
        var destinations = new Dictionary<int, int>();
        foreach (DataRow payment in payments)
        {
            int oldId = Id(payment, Keys[1]), finalId = finalLinks.ContainsKey(Id(payment, Keys[2])) ? finalLinks[Id(payment, Keys[2])] : oldId;
            if (finalId > 0) destinations[finalId] = (destinations.ContainsKey(finalId) ? destinations[finalId] : 0) + 1;
            decimal amount = Amount(payment, "rentLicPay_Amount");
            if (details.ContainsKey(oldId) && Id(details[oldId], Keys[0]) == Id(payment, Keys[0])) originalTotals[oldId] = (originalTotals.ContainsKey(oldId) ? originalTotals[oldId] : 0m) + amount;
            if (details.ContainsKey(finalId) && Id(details[finalId], Keys[0]) == Id(payment, Keys[0])) finalTotals[finalId] = (finalTotals.ContainsKey(finalId) ? finalTotals[finalId] : 0m) + amount;
        }
        Require(finalLinks.Values.All(id => destinations[id] == 1), "A final sequence destination is occupied by another receipt.");
        Require(details.Keys.All(id => Math.Max(0m, Amount(details[id], "rd_amount") - (finalTotals.ContainsKey(id) ? finalTotals[id] : 0m))
            <= Math.Max(0m, Amount(details[id], "rd_amount") - (originalTotals.ContainsKey(id) ? originalTotals[id] : 0m))),
            "Receipt sequencing increases an existing receipt-based outstanding balance.");
        return flags;
    }
    static DataTable ContractRepairs(DataSet snapshot, DataTable plan)
    {
        var dates = NewDatePlan();
        var meta = snapshot.Tables["Meta"].Rows[0];
        Require(meta.Table.Columns.Contains("ContractRentalId") && !meta.IsNull("ContractRentalId"), "An explicitly reviewed rental is required.");
        int rentalId = Convert.ToInt32(meta["ContractRentalId"]);
        var rentals = ById(snapshot.Tables["TargetRentals"], Keys[0]);
        var sourceRentals = ById(snapshot.Tables["SourceRentals"], Keys[0]);
        Require(rentalId > 0 && rentals.ContainsKey(rentalId) && sourceRentals.ContainsKey(rentalId), "Reviewed rental missing from a catalog.");
        DataRow rental = rentals[rentalId];
        Require(new[] { "customerID", "companyLicencesID", "licencesShopID", "rentLicense_from", "rentLicense_to", "rentLicense_noOfMonths" }
            .All(c => Object.Equals(rental[c], sourceRentals[rentalId][c])), "Contract identity or schedule changed since B4.");
        Require(!rental.IsNull("rentLicense_from") && !rental.IsNull("rentLicense_to"), "Contract dates required.");
        DateTime start = (DateTime)rental["rentLicense_from"];
        int count = Id(rental, "rentLicense_noOfMonths");
        Require(start >= new DateTime(1753, 1, 1) && start.Day == 1 && start.TimeOfDay == TimeSpan.Zero
            && count >= 1 && count <= 1000 && start.Year * 12 + start.Month - 1 + count < 10000 * 12, "Contract must define a bounded full-calendar schedule.");
        Require((DateTime)rental["rentLicense_to"] == start.AddMonths(count).AddDays(-1), "Contract end does not corroborate the installment count.");
        var details = snapshot.Tables["TargetDetails"].Rows.Cast<DataRow>().Where(d => Id(d, Keys[0]) == rentalId).OrderBy(d => Id(d, "rd_mNo")).ToArray();
        Require(details.Length == count && details.Select(d => Id(d, "rd_mNo")).SequenceEqual(Enumerable.Range(1, count)), "Contract requires complete unique installment ordinals.");
        Require(details.All(d => ValidMonthlyDates(d) && !NeedsCalendarDates(d) && Amount(d, "rd_amount") > 0 && !d.IsNull("rd_isPaid")), "Contract repair requires existing positive full-calendar installments.");
        var payments = snapshot.Tables["TargetPayments"].Rows.Cast<DataRow>().ToArray();
        var receipts = payments.Where(p => Id(p, Keys[0]) == rentalId).ToArray();
        Require(receipts.Length > 0 && receipts.All(p => !p.IsNull("rentLicPay_ForDate") && Amount(p, "rentLicPay_Amount") > 0), "Valid current receipt evidence required.");
        Require(receipts.Select(p => MonthKey(p, false)).Distinct().Count() == receipts.Length, "Duplicate receipt billing months require accounting evidence.");
        var byMonth = receipts.ToDictionary(p => new DateTime(((DateTime)p["rentLicPay_ForDate"]).Year, ((DateTime)p["rentLicPay_ForDate"]).Month, 1));
        Require(byMonth.Keys.All(m => m >= start && m < start.AddMonths(count)), "A receipt lies outside the corroborated contract schedule.");
        var sourceDetails = ById(snapshot.Tables["SourceDetails"], Keys[1]);
        var sourcePayments = ById(snapshot.Tables["SourcePayments"], Keys[2]);
        var finalLinks = new Dictionary<int, int>();
        var detailIds = new HashSet<int>(details.Select(d => Id(d, Keys[1])));
        Require(!payments.Any(p => Id(p, Keys[0]) != rentalId && detailIds.Contains(Id(p, Keys[1]))), "Another rental's receipt occupies this schedule.");
        for (int i = 0; i < details.Length; i++)
        {
            DataRow detail = details[i]; int detailId = Id(detail, Keys[1]);
            DateTime month = start.AddMonths(i), end = month.AddMonths(1).AddDays(-1);
            DataRow receipt; bool hasReceipt = byMonth.TryGetValue(month, out receipt);
            Require(Paid(detail) == hasReceipt, "Contract reconstruction would change paid coverage; independent accounting evidence is required.");
            if (hasReceipt)
            {
                Require(Object.Equals(detail["rd_amount"], receipt["rentLicPay_Amount"]), "Receipt amount does not corroborate the numbered installment.");
                finalLinks.Add(Id(receipt, Keys[2]), detailId);
                if (Id(receipt, Keys[1]) != detailId)
                {
                    Require(sourcePayments.ContainsKey(Id(receipt, Keys[2])) && SameRow(receipt, sourcePayments[Id(receipt, Keys[2])])
                        && sourceDetails.ContainsKey(detailId) && SameRow(detail, sourceDetails[detailId]), "Changed client receipt or destination must not be rewritten.");
                    if (plan != null) plan.Rows.Add(Id(receipt, Keys[2]), receipt[Keys[1]], detailId, "Reviewed contract dates and complete ordinals; unique ForDate month and exact amount; paid coverage preserved.");
                }
            }
            if ((DateTime)detail["rd_fromDate"] != month || (DateTime)detail["rd_toDate"] != end)
            {
                Require(sourceDetails.ContainsKey(detailId) && SameRow(detail, sourceDetails[detailId]), "Changed client installment dates must not be rewritten.");
                dates.Rows.Add(detailId, detail["rd_fromDate"], detail["rd_toDate"], month, end, rentalId,
                    hasReceipt ? receipt[Keys[2]] : DBNull.Value, "Contract start and ordinal independently corroborated by unique receipt ForDate and exact charge.");
            }
        }
        // Check every physical destination and old report balance, including rows outside this rental.
        var allDetails = ById(snapshot.Tables["TargetDetails"], Keys[1]);
        var originalTotals = new Dictionary<int, decimal>(); var finalTotals = new Dictionary<int, decimal>();
        var destinations = new Dictionary<int, int>();
        foreach (DataRow payment in payments)
        {
            int oldId = Id(payment, Keys[1]), finalId = finalLinks.ContainsKey(Id(payment, Keys[2])) ? finalLinks[Id(payment, Keys[2])] : oldId;
            if (finalId > 0) destinations[finalId] = (destinations.ContainsKey(finalId) ? destinations[finalId] : 0) + 1;
            decimal amount = Amount(payment, "rentLicPay_Amount");
            if (allDetails.ContainsKey(oldId) && Id(allDetails[oldId], Keys[0]) == Id(payment, Keys[0])) originalTotals[oldId] = (originalTotals.ContainsKey(oldId) ? originalTotals[oldId] : 0m) + amount;
            if (allDetails.ContainsKey(finalId) && Id(allDetails[finalId], Keys[0]) == Id(payment, Keys[0])) finalTotals[finalId] = (finalTotals.ContainsKey(finalId) ? finalTotals[finalId] : 0m) + amount;
        }
        Require(finalLinks.Values.All(id => destinations[id] == 1), "Final receipt destinations are not unique.");
        Require(allDetails.Keys.All(id => Math.Max(0m, Amount(allDetails[id], "rd_amount") - (finalTotals.ContainsKey(id) ? finalTotals[id] : 0m))
            <= Math.Max(0m, Amount(allDetails[id], "rd_amount") - (originalTotals.ContainsKey(id) ? originalTotals[id] : 0m))), "Contract repair increases a receipt-based outstanding balance.");
        return dates;
    }
    static DataTable DetailDates(DataSet snapshot, DataTable plan)
    {
        if (UseContractOrdinals(snapshot)) return ContractRepairs(snapshot, null);
        var result = NewDatePlan();
        if (!UseCalendarMonths(snapshot)) return result;
        bool normalizeUnreceipted = NormalizeUnreceiptedMonths(snapshot);
        var rentals = ById(snapshot.Tables["TargetRentals"], Keys[0]);
        var payments = snapshot.Tables["TargetPayments"].Rows.Cast<DataRow>().GroupBy(p => Id(p, Keys[0])).ToDictionary(g => g.Key, g => g.ToArray());
        foreach (var group in snapshot.Tables["TargetDetails"].Rows.Cast<DataRow>().GroupBy(d => Id(d, Keys[0])).OrderBy(g => g.Key))
        {
            int rentalId = group.Key;
            DataRow[] details = group.OrderBy(d => Id(d, "rd_mNo")).ToArray();
            if (!rentals.ContainsKey(rentalId) || !details.Any(NeedsCalendarDates)) continue;
            // Match a complete rental independently of the suspect links. The installment
            // ordinal and unique chronological receipt months must agree in count and amount.
            if (details.Any(d => !ValidMonthlyDates(d) || d.IsNull("rd_amount") || Amount(d, "rd_amount") < 0 || d.IsNull("rd_isPaid"))) continue;
            if (details.Where((d, i) => Id(d, "rd_mNo") != i + 1).Any()) continue;
            if (details.Select(CalendarStart).Distinct().Count() != details.Length) continue;
            if (details.Skip(1).Where((d, i) => (DateTime)d["rd_fromDate"] <= (DateTime)details[i]["rd_fromDate"]).Any()) continue;
            DataRow[] receipts = payments.ContainsKey(rentalId) ? payments[rentalId] : new DataRow[0];
            if (receipts.Length > 0 && details.Any(d => Amount(d, "rd_amount") <= 0)) continue;
            if (receipts.Any(p => p.IsNull("rentLicPay_ForDate") || Amount(p, "rentLicPay_Amount") <= 0)) continue;
            if (receipts.Select(p => MonthKey(p, false)).Distinct().Count() != receipts.Length || receipts.Length > details.Length) continue;
            receipts = receipts.OrderBy(p => (DateTime)p["rentLicPay_ForDate"]).ToArray();
            if (receipts.Length == 0 && !normalizeUnreceipted) continue;
            if (details.Where((d, i) => Paid(d) != (i < receipts.Length)).Any()) continue;
            // Stored links are only corroboration after the independent sequence match.
            if (receipts.Where((p, i) => !Object.Equals(p["rentLicPay_Amount"], details[i]["rd_amount"]) || Id(p, Keys[1]) != Id(details[i], Keys[1])).Any()) continue;
            var starts = new List<DateTime>(); bool valid = true;
            for (int i = 0; i < details.Length; i++)
            {
                DateTime month;
                if (receipts.Length == 0) month = CalendarStart(details[i]);
                else if (i < receipts.Length)
                {
                    DateTime forDate = (DateTime)receipts[i]["rentLicPay_ForDate"];
                    month = new DateTime(forDate.Year, forDate.Month, 1);
                }
                else
                {
                    DateTime last = (DateTime)receipts[receipts.Length - 1]["rentLicPay_ForDate"];
                    try { month = new DateTime(last.Year, last.Month, 1).AddMonths(i - receipts.Length + 1); }
                    catch (ArgumentOutOfRangeException) { valid = false; break; }
                }
                if (month < new DateTime(1753, 1, 1) || (!NeedsCalendarDates(details[i]) && CalendarStart(details[i]) != month)) { valid = false; break; }
                starts.Add(month);
            }
            if (!valid || starts.Distinct().Count() != details.Length) continue;
            for (int i = 0; i < details.Length; i++)
            {
                DateTime from = starts[i], to = new DateTime(from.Year, from.Month, DateTime.DaysInMonth(from.Year, from.Month));
                DataRow d = details[i];
                if ((DateTime)d["rd_fromDate"] == from && (DateTime)d["rd_toDate"] == to) continue;
                string basis = receipts.Length == 0 ? "User-approved start-date calendar month; no receipts; remains unpaid."
                    : i < receipts.Length ? "Receipt ForDate month; independent ordinal and exact amount match."
                    : "Unpaid continuation after last receipt billing month; remains unpaid.";
                result.Rows.Add(Id(d, Keys[1]), d["rd_fromDate"], d["rd_toDate"], from, to, rentalId,
                    i < receipts.Length ? receipts[i][Keys[2]] : DBNull.Value, basis);
            }
        }
        return result;
    }
    static void ReplacePlans(DataSet snapshot)
    {
        DataTable plan = Plan(snapshot);
        DataTable dates = DetailDates(snapshot, plan);
        DataTable flags = UseReceiptSequence(snapshot) ? SequenceRepairs(snapshot, null) : null;
        if (snapshot.Tables.Contains("Plan")) snapshot.Tables.Remove("Plan");
        if (snapshot.Tables.Contains("DetailDatePlan")) snapshot.Tables.Remove("DetailDatePlan");
        if (snapshot.Tables.Contains("PaidFlagPlan")) snapshot.Tables.Remove("PaidFlagPlan");
        snapshot.Tables.Add(plan);
        if (UseCalendarMonths(snapshot) || UseContractOrdinals(snapshot)) snapshot.Tables.Add(dates);
        if (flags != null) snapshot.Tables.Add(flags);
    }
    public static void EnableReceiptSequenceRepair(DataSet snapshot, int rentalId, DateTime firstMonth, int[] firstPayments)
    {
        Require(snapshot.Tables.Contains("Meta") && snapshot.Tables["Meta"].Rows.Count == 1, "Package metadata required.");
        DataTable meta = snapshot.Tables["Meta"];
        Require(!UseInstallmentAmount(snapshot) && !snapshot.Tables.Contains("BillingDateCorrections")
            && !meta.Columns.Contains("ContractRentalId") && !meta.Columns.Contains("UnreceiptedMonthPolicy")
            && (!meta.Columns.Contains("MonthPolicy") || Convert.ToString(meta.Rows[0]["MonthPolicy"]) == "LegacyCutoff"
                || Convert.ToString(meta.Rows[0]["MonthPolicy"]) == "ReceiptSequence"), "Receipt sequencing requires a separate reviewed package.");
        Require(firstPayments != null && firstPayments.Length > 0, "Ordered receipt anchors are required.");
        if (!meta.Columns.Contains("MonthPolicy")) meta.Columns.Add("MonthPolicy");
        if (!meta.Columns.Contains("SequenceRentalId")) meta.Columns.Add("SequenceRentalId", typeof(int));
        if (!meta.Columns.Contains("SequenceFromMonth")) meta.Columns.Add("SequenceFromMonth", typeof(DateTime));
        if (!meta.Columns.Contains("SequenceFirstPaymentIds")) meta.Columns.Add("SequenceFirstPaymentIds");
        meta.Rows[0]["MonthPolicy"] = "ReceiptSequence";
        meta.Rows[0]["SequenceRentalId"] = rentalId;
        meta.Rows[0]["SequenceFromMonth"] = firstMonth;
        meta.Rows[0]["SequenceFirstPaymentIds"] = String.Join(",", firstPayments.Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        ReplacePlans(snapshot);
    }
    public static void EnableContractMonthRepair(DataSet snapshot, int rentalId)
    {
        Require(snapshot.Tables.Contains("Meta") && snapshot.Tables["Meta"].Rows.Count == 1, "Package metadata required.");
        if (!snapshot.Tables["Meta"].Columns.Contains("MonthPolicy")) snapshot.Tables["Meta"].Columns.Add("MonthPolicy");
        if (!snapshot.Tables["Meta"].Columns.Contains("ContractRentalId")) snapshot.Tables["Meta"].Columns.Add("ContractRentalId", typeof(int));
        snapshot.Tables["Meta"].Rows[0]["MonthPolicy"] = "ContractOrdinal";
        snapshot.Tables["Meta"].Rows[0]["ContractRentalId"] = rentalId;
        ReplacePlans(snapshot);
    }
    public static void EnableCalendarMonths(DataSet snapshot)
    {
        EnableCalendarMonths(snapshot, false);
    }
    public static void EnableCalendarMonths(DataSet snapshot, bool normalizeWithoutReceipts)
    {
        Require(snapshot.Tables.Contains("Meta") && snapshot.Tables["Meta"].Rows.Count == 1, "Package metadata required for calendar-month policy.");
        if (!snapshot.Tables["Meta"].Columns.Contains("MonthPolicy")) snapshot.Tables["Meta"].Columns.Add("MonthPolicy");
        snapshot.Tables["Meta"].Rows[0]["MonthPolicy"] = "CalendarMonth";
        if (!snapshot.Tables["Meta"].Columns.Contains("UnreceiptedMonthPolicy")) snapshot.Tables["Meta"].Columns.Add("UnreceiptedMonthPolicy");
        snapshot.Tables["Meta"].Rows[0]["UnreceiptedMonthPolicy"] = normalizeWithoutReceipts ? "StartMonth" : "Keep";
        ReplacePlans(snapshot);
    }
    public static void CorrectBillingMonth(DataSet snapshot, int paymentId, int year, int month)
    {
        // The month must be provided from explicit receipt evidence, never inferred from ID order.
        var payments = ById(snapshot.Tables["TargetPayments"], Keys[2]);
        Require(payments.ContainsKey(paymentId) && !payments[paymentId].IsNull("rentLicPay_ForDate"), "Receipt with an existing billing date is required.");
        DateTime original = (DateTime)payments[paymentId]["rentLicPay_ForDate"];
        DateTime requested = new DateTime(year, month, 1);
        DateTime corrected = original.AddMonths((requested.Year - original.Year) * 12 + requested.Month - original.Month);
        Require(corrected != original, "The confirmed month already matches the receipt.");
        if (!snapshot.Tables.Contains("BillingDateCorrections"))
        {
            var corrections = new DataTable("BillingDateCorrections");
            corrections.Columns.Add("PaymentId", typeof(int)); corrections.Columns.Add("NewForDate", typeof(DateTime));
            snapshot.Tables.Add(corrections);
        }
        snapshot.Tables["BillingDateCorrections"].Rows.Add(paymentId, corrected);
        ReplacePlans(snapshot);
    }
    public static DataSet Preview(string connectionString, string sourceDatabase)
    {
        return Preview(connectionString, sourceDatabase, false);
    }
    public static DataSet Preview(string connectionString, string sourceDatabase, bool useInstallmentAmount)
    {
        using (var connection = new SqlConnection(connectionString))
        {
            connection.Open(); var snapshot = Capture(connection, sourceDatabase, null);
            var meta = new DataTable("Meta"); meta.Columns.Add("SourceDatabase"); meta.Columns.Add("TargetDatabase"); meta.Columns.Add("Server"); meta.Columns.Add("CapturedUtc", typeof(DateTime));
            meta.Columns.Add("AmountPolicy");
            meta.Rows.Add(sourceDatabase, connection.Database, connection.DataSource, DateTime.UtcNow, useInstallmentAmount ? "Installment" : "Receipt");
            snapshot.Tables.Add(meta); snapshot.Tables.Add(Plan(snapshot)); return snapshot;
        }
    }
    public static void SavePackage(DataSet package, string path)
    {
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) package.WriteXml(file, XmlWriteMode.WriteSchema);
    }
    public static DataSet LoadPackage(string path)
    {
        var package = new DataSet();
        using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null })) package.ReadXml(reader, XmlReadMode.ReadSchema);
        return package;
    }
    public static void Apply(string connectionString, string sourceDatabase, DataSet package, bool rollback)
    {
        using (var connection = new SqlConnection(connectionString))
        {
            connection.Open();
            Require(package.Tables.Contains("Meta") && package.Tables["Meta"].Rows.Count == 1, "Invalid package metadata.");
            DataRow meta = package.Tables["Meta"].Rows[0];
            Require((string)meta["SourceDatabase"] == sourceDatabase && (string)meta["TargetDatabase"] == connection.Database && (string)meta["Server"] == connection.DataSource, "Package database/server mismatch.");
            DataTable plan = Plan(package);
            bool calendarMonth = UseCalendarMonths(package) || UseContractOrdinals(package);
            DataTable dates = DetailDates(package, plan);
            Require(calendarMonth ? package.Tables.Contains("DetailDatePlan") && SameTable(dates, package.Tables["DetailDatePlan"], "DetailId") : !package.Tables.Contains("DetailDatePlan"), "Package installment-date plan does not match its evidence and month policy.");
            bool receiptSequence = UseReceiptSequence(package);
            DataTable flags = receiptSequence ? SequenceRepairs(package, null) : NewPaidFlagPlan();
            Require(receiptSequence ? package.Tables.Contains("PaidFlagPlan") && SameTable(flags, package.Tables["PaidFlagPlan"], "DetailId") : !package.Tables.Contains("PaidFlagPlan"),
                "Package paid-flag plan does not match its evidence and explicit sequence policy.");
            bool useInstallmentAmount = UseInstallmentAmount(package);
            bool correctDates = BillingDateCorrections(package).Count > 0 || receiptSequence;
            Require(SameTable(plan, package.Tables["Plan"], "PaymentId"), "Package plan does not match its evidence.");
            Require(plan.Rows.Count > 0 || dates.Rows.Count > 0, "No independently verified corrections in this package.");
            var after = package.Copy(); var afterPayments = ById(after.Tables["TargetPayments"], Keys[2]);
            foreach (DataRow row in plan.Rows)
            {
                afterPayments[(int)row["PaymentId"]][Keys[1]] = row["NewDetailId"];
                if (useInstallmentAmount) afterPayments[(int)row["PaymentId"]]["rentLicPay_Amount"] = row["NewAmount"];
                if (correctDates) afterPayments[(int)row["PaymentId"]]["rentLicPay_ForDate"] = row["NewForDate"];
            }
            var afterDetails = ById(after.Tables["TargetDetails"], Keys[1]);
            foreach (DataRow row in dates.Rows)
            {
                afterDetails[(int)row["DetailId"]]["rd_fromDate"] = row["NewFromDate"];
                afterDetails[(int)row["DetailId"]]["rd_toDate"] = row["NewToDate"];
            }
            foreach (DataRow row in flags.Rows) afterDetails[(int)row["DetailId"]]["rd_isPaid"] = row["NewIsPaid"];
            using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
            {
                try
                {
                    using (var command = new SqlCommand("SET XACT_ABORT ON; DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'BarakalAlkheir.LicenceRentals',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=10000; IF @r<0 RAISERROR('Cannot lock licence rentals.',16,1);", connection, transaction)) command.ExecuteNonQuery();
                    var current = Capture(connection, sourceDatabase, transaction);
                    Require(SameSnapshot(current, rollback ? after : package), "Source or target changed since preview; no corrections applied.");
                    if (plan.Rows.Count > 0)
                        using (var command = new SqlCommand("SELECT COUNT(*) FROM sys.triggers WHERE parent_id=OBJECT_ID('dbo.RentLicensesPayment') AND is_disabled=0", connection, transaction))
                            Require(Convert.ToInt32(command.ExecuteScalar()) == 0, "Review enabled receipt triggers before applying a correction.");
                    if (dates.Rows.Count > 0 || flags.Rows.Count > 0)
                        using (var command = new SqlCommand("SELECT COUNT(*) FROM sys.triggers WHERE parent_id=OBJECT_ID('dbo.RentLicensesDetails') AND is_disabled=0", connection, transaction))
                            Require(Convert.ToInt32(command.ExecuteScalar()) == 0, "Review enabled installment triggers before applying a correction.");
                    if (dates.Rows.Count > 0)
                    {
                        using (var command = new SqlCommand("CREATE TABLE #LicenceDateRepair(DetailId int NOT NULL PRIMARY KEY,FromDate datetime NOT NULL,ToDate datetime NOT NULL);", connection, transaction)) command.ExecuteNonQuery();
                        foreach (DataRow row in dates.Rows)
                            using (var command = new SqlCommand("INSERT #LicenceDateRepair(DetailId,FromDate,ToDate) VALUES(@id,@from,@to)", connection, transaction))
                            {
                                command.Parameters.Add("@id", SqlDbType.Int).Value = row["DetailId"];
                                command.Parameters.Add("@from", SqlDbType.DateTime).Value = row[rollback ? "OldFromDate" : "NewFromDate"];
                                command.Parameters.Add("@to", SqlDbType.DateTime).Value = row[rollback ? "OldToDate" : "NewToDate"];
                                command.ExecuteNonQuery();
                            }
                        using (var command = new SqlCommand("UPDATE d SET rd_fromDate=r.FromDate,rd_toDate=r.ToDate FROM dbo.RentLicensesDetails d JOIN #LicenceDateRepair r ON r.DetailId=d.rentLicencesDetailsID;", connection, transaction)) { command.CommandTimeout = 120; command.ExecuteNonQuery(); }
                    }
                    if (plan.Rows.Count > 0)
                    {
                        using (var command = new SqlCommand("CREATE TABLE #LicenceLinkRepair(PaymentId int NOT NULL PRIMARY KEY,DetailId int NULL,Amount real NULL,ForDate datetime NULL);", connection, transaction)) command.ExecuteNonQuery();
                        foreach (DataRow row in plan.Rows)
                            using (var command = new SqlCommand("INSERT #LicenceLinkRepair(PaymentId,DetailId,Amount,ForDate) VALUES(@id,@detail,@amount,@date)", connection, transaction))
                            {
                                command.Parameters.AddWithValue("@id", row["PaymentId"]); command.Parameters.AddWithValue("@detail", row[rollback ? "OldDetailId" : "NewDetailId"]);
                                command.Parameters.Add("@amount", SqlDbType.Real).Value = useInstallmentAmount ? row[rollback ? "OldAmount" : "NewAmount"] : DBNull.Value;
                                command.Parameters.Add("@date", SqlDbType.DateTime).Value = correctDates ? row[rollback ? "OldForDate" : "NewForDate"] : DBNull.Value;
                                command.ExecuteNonQuery();
                            }
                        string update = "UPDATE p SET rentLicencesDetailsID=r.DetailId" + (useInstallmentAmount ? ",rentLicPay_Amount=r.Amount" : "") + (correctDates ? ",rentLicPay_ForDate=r.ForDate" : "") + " FROM dbo.RentLicensesPayment p JOIN #LicenceLinkRepair r ON r.PaymentId=p.rentLicensePaymentID;";
                        using (var command = new SqlCommand(update, connection, transaction)) { command.CommandTimeout = 120; command.ExecuteNonQuery(); }
                    }
                    if (flags.Rows.Count > 0)
                    {
                        using (var command = new SqlCommand("CREATE TABLE #LicencePaidFlagRepair(DetailId int NOT NULL PRIMARY KEY,IsPaid bit NOT NULL);", connection, transaction)) command.ExecuteNonQuery();
                        foreach (DataRow row in flags.Rows)
                            using (var command = new SqlCommand("INSERT #LicencePaidFlagRepair(DetailId,IsPaid) VALUES(@id,@paid)", connection, transaction))
                            {
                                command.Parameters.Add("@id", SqlDbType.Int).Value = row["DetailId"];
                                command.Parameters.Add("@paid", SqlDbType.Bit).Value = row[rollback ? "OldIsPaid" : "NewIsPaid"];
                                command.ExecuteNonQuery();
                            }
                        using (var command = new SqlCommand("UPDATE d SET rd_isPaid=r.IsPaid FROM dbo.RentLicensesDetails d JOIN #LicencePaidFlagRepair r ON r.DetailId=d.rentLicencesDetailsID;", connection, transaction)) { command.CommandTimeout = 120; command.ExecuteNonQuery(); }
                    }
                    Require(SameSnapshot(Capture(connection, sourceDatabase, transaction), rollback ? package : after), "Verification failed; the entire correction is rolled back.");
                    transaction.Commit();
                }
                catch { try { transaction.Rollback(); } catch (InvalidOperationException) { } throw; }
            }
        }
    }
}
