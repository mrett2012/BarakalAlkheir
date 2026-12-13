using System;
using System.Linq;
using BarakalAlkheir.Model;
using BarakalAlkheir.components;
using Telerik.WinControls.UI;

namespace BarakalAlkheir.Lic
{
    public partial class frmfindLicencesPayment : RadForm
    {
        public bool found = false;
        public int licID = -1;
        public string licNO = "";
        public string licName = "";
        private const int PageSize = 100;
        private int currentPage;

        public frmfindLicencesPayment()
        {
            InitializeComponent();
            ResetResults();
        }

        private void frmfindLicences_Load(object sender, EventArgs e)
        {
            txtVoucherNo.Select();
        }

        private void ResetResults()
        {
            GView.Rows.Clear();
            status.Text = "أدخل بيانات البحث ثم اضغط Enter";
            btnOK.Enabled = next.Enabled = previous.Enabled = false;
        }

        private async void SearchPage(int page)
        {
            string voucher = txtVoucherNo.Text.Trim(), licence = txtlicenseNo.Text.Trim();
            string code = txtlicenseLinkCode.Text.Trim(), company = txtcommercialName.Text.Trim();
            string automated = txtlicenseAutomatedNumber.Text.Trim();
            ResetResults();
            if (page < 0 || (voucher.Length + licence.Length + code.Length + company.Length + automated.Length == 0)) return;
            await FormLoading.RunAsync(this, async () =>
            {
                var rows = await FormLoading.ReadAsync(this, () =>
                {
                    using (var db = new BarakeitAlkheirEntities())
                    {
                        var query = db.RentLicensesDetails.Where(d => d.rd_isPaid == true);
                        if (voucher.Length > 0) query = query.Where(d => d.rentLicPay_VouNo.Contains(voucher));
                        if (licence.Length > 0) query = query.Where(d => d.RentLicens.CompanyLicence.licenseNo.Contains(licence));
                        if (code.Length > 0) query = query.Where(d => d.RentLicens.CompanyLicence.licenseLinkCode.Contains(code));
                        if (company.Length > 0) query = query.Where(d => d.RentLicens.CompanyLicence.commercialName.Contains(company));
                        if (automated.Length > 0) query = query.Where(d => d.RentLicens.CompanyLicence.licenseAutomatedNumber.Contains(automated));
                        return query.OrderByDescending(d => d.rentLicPay_PaymentDate).ThenByDescending(d => d.rentLicencesDetailsID)
                            .Skip(page * PageSize).Take(PageSize + 1).Select(d => new
                            {
                                d.rentLicencesDetailsID, d.rd_amount, d.rentLicPay_VouNo, d.rd_fromDate, d.rentLicPay_PaymentDate,
                                d.RentLicens.CompanyLicence.licenseNo, d.RentLicens.CompanyLicence.licenseLinkCode,
                                d.RentLicens.CompanyLicence.commercialName
                            }).ToList();
                    }
                });
                GView.BeginUpdate();
                try
                {
                    foreach (var item in rows.Take(PageSize))
                    {
                        int index = GView.Rows.Add(item.rentLicPay_VouNo, item.licenseNo, item.licenseLinkCode,
                            item.commercialName, PaymentContract.Month(item.rd_fromDate),
                            item.rentLicPay_PaymentDate.HasValue ? AppDateFormat.Format(item.rentLicPay_PaymentDate.Value) : "—",
                            PaymentContract.Amount(item.rd_amount));
                        GView.Rows[index].Tag = item.rentLicencesDetailsID;
                    }
                }
                finally { GView.EndUpdate(); }
                currentPage = page;
                previous.Enabled = page > 0;
                next.Enabled = rows.Count > PageSize;
                status.Text = rows.Count == 0 ? "لا توجد نتائج" : "صفحة " + (page + 1);
                btnOK.Enabled = rows.Count > 0;
                if (btnOK.Enabled)
                {
                    GView.CurrentRow = GView.Rows[0];
                    GView.Focus();
                }
            });
        }

        private void SelectReceipt()
        {
            if (!btnOK.Enabled || GView.CurrentRow == null || !(GView.CurrentRow.Tag is int)) return;
            licID = (int)GView.CurrentRow.Tag;
            found = true;
            Close();
        }
    }
}
