using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Globalization;
using System.Linq;
using BarakalAlkheir.Model;

namespace BarakalAlkheir.Lic
{
    internal sealed class PaymentSearch
    {
        internal string Term = "", Licence = "", Company = "", Link = "", CivilId = "", Automated = "";
        internal string Unified = "", Governorate = "", Area = "";

        internal bool IsEmpty
        {
            get
            {
                return Term.Length == 0 && Licence.Length == 0 && Company.Length == 0 && Link.Length == 0 &&
                    CivilId.Length == 0 && Automated.Length == 0 && Unified.Length == 0 && Governorate.Length == 0 && Area.Length == 0;
            }
        }
    }

    // Read-only snapshots. Writes always reload and validate the ledger inside LicenseRentalWorkflow.
    internal sealed class PaymentContract
    {
        internal const int PageSize = 100;
        public int Id { get; set; }
        public int? LicenceId { get; set; }
        public string Licence { get; set; }
        public string Number { get; set; }
        public string Company { get; set; }
        public string Customer { get; set; }
        public string Automated { get; set; }
        public string Link { get; set; }
        public bool Active { get; set; }
        public bool Eligible { get; set; }
        internal List<RentLicensesDetail> Details;
        internal Dictionary<int, string> Collectors;
        internal RentLicensesDetail Next;
        internal string BlockReason;

        private static IQueryable<PaymentContract> Contracts(IQueryable<RentLicens> rentals)
        {
            return rentals.Select(r => new PaymentContract
            {
                Id = r.rentLicenseID, LicenceId = r.companyLicencesID,
                Number = r.rentLicenseNo, Licence = r.CompanyLicence.licenseNo,
                Customer = r.Customer.customer_Name, Company = r.CompanyLicence.commercialName,
                Automated = r.CompanyLicence.licenseAutomatedNumber, Link = r.CompanyLicence.licenseLinkCode,
                Active = r.rentLicense_active == true,
                Eligible = r.CompanyLicence.isActive == true && r.CompanyLicence.isMainLicences == false
            });
        }

        internal static List<PaymentContract> Search(PaymentSearch filters, int page = 0)
        {
            using (var db = new BarakeitAlkheirEntities())
            {
                var query = db.RentLicenses.Where(r => r.rentLicense_active == true &&
                    r.CompanyLicence.isActive == true && r.CompanyLicence.isMainLicences == false);
                if (filters.Licence.Length > 0) query = query.Where(r => r.CompanyLicence.licenseNo.Contains(filters.Licence));
                if (filters.Company.Length > 0) query = query.Where(r => r.CompanyLicence.commercialName.Contains(filters.Company));
                if (filters.Link.Length > 0) query = query.Where(r => r.CompanyLicence.licenseLinkCode.Contains(filters.Link));
                if (filters.CivilId.Length > 0) query = query.Where(r => r.CompanyLicence.licensecivilID.Contains(filters.CivilId));
                if (filters.Automated.Length > 0) query = query.Where(r => r.CompanyLicence.licenseAutomatedNumber.Contains(filters.Automated));
                if (filters.Unified.Length > 0) query = query.Where(r => r.CompanyLicence.licenseUniqueNo.Contains(filters.Unified));
                if (filters.Governorate.Length > 0) query = query.Where(r => r.CompanyLicence.Mohafaza.Contains(filters.Governorate));
                if (filters.Area.Length > 0) query = query.Where(r => r.CompanyLicence.Mantaqa.Contains(filters.Area));
                string term = filters.Term;
                if (term.Length > 0)
                    query = query.Where(r => r.rentLicenseNo.Contains(term) || r.CompanyLicence.licenseNo.Contains(term) ||
                        r.CompanyLicence.licenseAutomatedNumber.Contains(term) || r.CompanyLicence.licenseLinkCode.Contains(term) ||
                        r.CompanyLicence.licensecivilID.Contains(term) || r.CompanyLicence.licenseUniqueNo.Contains(term) ||
                        r.CompanyLicence.commercialName.Contains(term) || r.Customer.customer_Name.Contains(term));
                return Contracts(query.OrderByDescending(r => r.rentLicenseNo == term || r.CompanyLicence.licenseNo == term ||
                    r.CompanyLicence.licenseAutomatedNumber == term || r.CompanyLicence.licenseLinkCode == term ||
                    r.CompanyLicence.licensecivilID == term || r.CompanyLicence.licenseUniqueNo == term)
                    .ThenBy(r => r.CompanyLicence.licenseNo).ThenBy(r => r.rentLicenseID)
                    .Skip(page * PageSize).Take(PageSize + 1)).ToList();
            }
        }

        internal static PaymentContract Load(int rentalId, int receiptId = -1)
        {
            using (var db = new BarakeitAlkheirEntities())
            {
                if (receiptId > 0)
                    rentalId = db.RentLicensesDetails.Where(d => d.rentLicencesDetailsID == receiptId && d.rd_isPaid == true)
                        .Select(d => d.rentLicenseID).FirstOrDefault() ?? -1;
                var contract = Contracts(db.RentLicenses.Where(r => r.rentLicenseID == rentalId)).SingleOrDefault();
                if (contract == null) throw new InvalidOperationException("تعذر العثور على العقد أو الوصل. يرجى إعادة البحث");
                contract.Details = db.RentLicensesDetails.AsNoTracking().Where(d => d.rentLicenseID == rentalId)
                    .OrderBy(d => d.rd_fromDate).ThenBy(d => d.rd_mNo).ThenBy(d => d.rentLicencesDetailsID).ToList();
                // Former collectors are still part of the receipt history.
                contract.Collectors = db.Employees.Where(e => db.RentLicensesDetails.Any(d =>
                    d.rentLicenseID == rentalId && d.rd_isPaid == true && d.rentLicPay_mandoubID == e.employeeID))
                    .Select(e => new { e.employeeID, e.emp_namefullar })
                    .ToDictionary(e => e.employeeID, e => e.emp_namefullar);
                if (!contract.Active) contract.BlockReason = "العقد منتهٍ · للعرض فقط";
                else if (!contract.Eligible) contract.BlockReason = "الرخصة غير متاحة للتحصيل";
                else if (db.RentLicenses.Any(r => r.companyLicencesID == contract.LicenceId &&
                    r.rentLicense_active == true && r.rentLicenseID != rentalId))
                    contract.BlockReason = "يوجد أكثر من عقد نشط للرخصة. يرجى مراجعة العقود";
                else
                {
                    try
                    {
                        LicenseRentalWorkflow.ValidatePaymentDetails(contract.Details);
                        var next = contract.Details.FirstOrDefault(d => d.rd_isPaid == false);
                        if (contract.Details.Count == 0) contract.BlockReason = "لا توجد أقساط لهذا العقد";
                        else if (next == null) contract.BlockReason = "جميع الأقساط مدفوعة";
                        else if (LicenseRentalRules.Amount(next.rd_amount) <= 0) contract.BlockReason = "قيمة القسط التالي غير صالحة للتحصيل";
                        else contract.Next = next;
                    }
                    catch (InvalidOperationException ex) { contract.BlockReason = ex.Message; }
                }
                return contract;
            }
        }

        internal static string Month(DateTime? start)
        {
            return start.HasValue ? LicenseRentalRules.BillingDate(start.Value).ToString("MM/yyyy", CultureInfo.InvariantCulture) : "—";
        }

        internal static string Amount(float? amount)
        {
            return amount.HasValue ? LicenseRentalRules.Amount(amount).ToString("0.000#########################", CultureInfo.InvariantCulture) + " د.ك" : "—";
        }
    }
}
