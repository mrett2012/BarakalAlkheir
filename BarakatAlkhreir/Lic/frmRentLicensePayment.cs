using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using BarakalAlkheir.Model;
using BarakalAlkheir.components;
using Telerik.WinControls.UI;
using static BarakalAlkheir.Lic.PaymentLayout;

namespace BarakalAlkheir.Lic
{
    public partial class frmRentLicensePayment : RadForm
    {
        private PaymentContract contract;
        private int resultPage;
        private int lastCollector = -1;
        private bool canAdd, canEdit, canDelete, canFind, loadingAreas;

        public frmRentLicensePayment()
        {
            InitializeComponent();
        }

        private void frmRentLicensePayment_Load(object sender, EventArgs e)
        {
            FormLoading.Attach(this, async (s, args) =>
            {
                var events = MainClass.isSuperUser ? new List<string>() :
                    await FormLoading.ReadAsync(this, () => banner.ReadSecurity("frmRentLicensePayment"));
                SetPermissions(events, MainClass.isSuperUser);
                search.Focus();
            });
        }

        private void SetPermissions(List<string> events, bool superUser)
        {
            canAdd = superUser || events.Contains("add");
            canEdit = superUser || events.Contains("edit");
            canDelete = superUser || events.Contains("delete");
            canFind = superUser || events.Any(e => e == "view" || e == "search" || e == "delete" || e == "print");
            filters.Enabled = search.Enabled = btnSearch.Enabled = btnFindLicenses.Enabled = canFind || canAdd || canEdit;
            btnFind.Visible = canFind;
            UpdateActions();
        }

        private RentLicensesDetail Selected
        {
            get { return history.CurrentRow == null ? null : history.CurrentRow.Tag as RentLicensesDetail; }
        }

        private void UpdateActions()
        {
            bool active = contract != null && contract.Active;
            bool paid = Selected != null && Selected.rd_isPaid == true;
            string name;
            collector.Visible = paid && contract != null;
            collector.Text = paid && contract != null
                ? "المندوب   " + (contract.Collectors.TryGetValue(Selected.rentLicPay_mandoubID ?? -1, out name) ? name : "—")
                : "";
            btnAdd.Visible = canAdd && !results.Visible;
            btnAdd.Enabled = active && contract.Next != null;
            btnEdit.Visible = canEdit && paid;
            btnDelete.Visible = canDelete && paid;
            btnEdit.Enabled = btnDelete.Enabled = active && paid;
        }

        private void ShowMessage(string text, bool error = false)
        {
            message.ForeColor = error ? Danger : Teal;
            message.Text = text;
        }

        private void ClearContract()
        {
            contract = null;
            txtlicenseNo.Text = txtrentLicenseNo.Text = txtcommercialName.Text = txtCustomerName.Text = "—";
            results.Rows.Clear();
            history.Rows.Clear();
            results.Visible = btnSelect.Visible = false;
            previous.Visible = next.Visible = false;
            history.Visible = true;
            title.Text = "سجل الأقساط";
            UpdateActions();
        }

        private void SearchChanged(object sender, EventArgs e)
        {
            if (contract != null || results.Visible) ClearContract();
            ShowMessage("أدخل قيمة في حقل واحد أو أكثر ثم اضغط بحث أو Enter");
        }

        private void ResetFilters()
        {
            foreach (var input in new[] { search, licenceFilter, companyFilter, linkFilter, civilFilter, automatedFilter, unifiedFilter })
                input.Clear();
            if (governorate.SelectedIndex > 0) governorate.SelectedIndex = 0;
            SearchChanged(this, EventArgs.Empty);
        }

        private async void ToggleAdvanced(object sender, EventArgs e)
        {
            advanced.Visible = !advanced.Visible;
            btnFindLicenses.Text = advanced.Visible ? "إخفاء المزيد" : "بحث متقدم";
            if (advanced.Visible && governorate.Items.Count == 0)
                await FormLoading.RunAsync(this, async () =>
                {
                    loadingAreas = true;
                    try
                    {
                        await PublicClass.bindGovernorateAsync(governorate);
                        governorate.SelectedIndex = 0;
                    }
                    finally { loadingAreas = false; }
                });
            if (IsDisposed) return;
            if (advanced.Visible) unifiedFilter.Focus();
            else
            {
                unifiedFilter.Clear();
                if (governorate.SelectedIndex > 0) governorate.SelectedIndex = 0;
                search.Focus();
            }
        }

        private async void GovernorateChanged(object sender, EventArgs e)
        {
            if (loadingAreas) return;
            SearchChanged(sender, e);
            area.Items.Clear();
            int id;
            if (governorate.SelectedIndex <= 0 || !int.TryParse(Convert.ToString(governorate.SelectedValue), out id)) return;
            loadingAreas = true;
            try
            {
                await FormLoading.RunAsync(this, async () =>
                {
                    await PublicClass.bindGovernorateAreaAsync(area, id);
                    area.SelectedIndex = 0;
                });
            }
            finally { loadingAreas = false; }
        }

        private void SearchKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            SearchClick(sender, e);
        }

        private void SearchClick(object sender, EventArgs e)
        {
            SearchPage(0);
        }

        private async void SearchPage(int page)
        {
            if (!btnSearch.Enabled || page < 0) return;
            var criteria = new PaymentSearch
            {
                Term = search.Text.Trim(), Licence = licenceFilter.Text.Trim(), Company = companyFilter.Text.Trim(),
                Link = linkFilter.Text.Trim(), CivilId = civilFilter.Text.Trim(), Automated = automatedFilter.Text.Trim(),
                Unified = unifiedFilter.Text.Trim(),
                Governorate = governorate.SelectedIndex > 0 ? governorate.Text : "",
                Area = area.SelectedIndex > 0 ? area.Text : ""
            };
            ClearContract();
            if (criteria.IsEmpty)
            {
                ShowMessage("أدخل رقمًا أو اسمًا أو اختر المحافظة للبحث", true);
                search.Focus();
                return;
            }
            await FormLoading.RunAsync(this, async () =>
            {
                var matches = await FormLoading.ReadAsync(this, () => PaymentContract.Search(criteria, page));
                if (matches.Count == 1 && page == 0)
                {
                    BindContract(await FormLoading.ReadAsync(this, () => PaymentContract.Load(matches[0].Id)));
                    if (btnAdd.Enabled && btnAdd.Visible) btnAdd.Focus();
                    return;
                }
                if (matches.Count == 0)
                {
                    ShowMessage("لم يتم العثور على عقد نشط" + (canFind ? " · للدفعات السابقة استخدم بحث عن وصل" : ""), true);
                    search.SelectAll();
                    search.Focus();
                    return;
                }
                results.BeginUpdate();
                try
                {
                    foreach (var item in matches.Take(PaymentContract.PageSize))
                    {
                        int index = results.Rows.Add(item.Licence, item.Number, item.Company, item.Customer, item.Automated, item.Link);
                        results.Rows[index].Tag = item.Id;
                    }
                }
                finally { results.EndUpdate(); }
                title.Text = "نتائج البحث";
                history.Visible = false;
                results.Visible = btnSelect.Visible = true;
                resultPage = page;
                previous.Visible = next.Visible = page > 0 || matches.Count > PaymentContract.PageSize;
                previous.Enabled = page > 0;
                next.Enabled = matches.Count > PaymentContract.PageSize;
                UpdateActions();
                ShowMessage("صفحة " + (page + 1) + "   ·   اختر العقد بالنقر المزدوج أو بالضغط على Enter");
                results.CurrentRow = results.Rows[0];
                results.Focus();
            });
        }

        private async void SelectContract(object sender, EventArgs e)
        {
            if (!results.Visible || results.CurrentRow == null || !(results.CurrentRow.Tag is int)) return;
            await RefreshContract((int)results.CurrentRow.Tag);
            if (!IsDisposed && btnAdd.Enabled && btnAdd.Visible) btnAdd.Focus();
        }

        private Task RefreshContract(int id, int receiptId = -1, string notice = null)
        {
            if (contract == null || contract.Id != id) ClearContract();
            ShowMessage(notice ?? "");
            return FormLoading.RunAsync(this, async () =>
            {
                var data = await FormLoading.ReadAsync(this, () => PaymentContract.Load(id, id > 0 ? -1 : receiptId));
                BindContract(data, receiptId);
                if (notice != null) ShowMessage(notice + "   ·   " + message.Text);
            });
        }

        private void BindContract(PaymentContract data, int selectedId = -1)
        {
            ClearContract();
            contract = data;
            txtlicenseNo.Text = data.Licence ?? "—";
            txtrentLicenseNo.Text = data.Number ?? "—";
            txtcommercialName.Text = data.Company ?? "—";
            txtCustomerName.Text = data.Customer ?? "—";
            GridViewRowInfo target = null;
            history.BeginUpdate();
            try
            {
                foreach (var d in data.Details)
                {
                    bool paid = d.rd_isPaid == true;
                    string status = paid ? "✓  مدفوع" : d == data.Next ? "القسط التالي" : d.rd_isPaid == false ? "غير مدفوع" : "غير محدد";
                    int index = history.Rows.Add(PaymentContract.Month(d.rd_fromDate), PaymentContract.Amount(d.rd_amount),
                        status, paid ? d.rentLicPay_VouNo : "—", paid && d.rentLicPay_PaymentDate.HasValue
                            ? AppDateFormat.Format(d.rentLicPay_PaymentDate.Value) : "—");
                    var row = history.Rows[index];
                    row.Tag = d;
                    if (selectedId == d.rentLicencesDetailsID || (selectedId < 0 && d == data.Next)) target = row;
                }
            }
            finally { history.EndUpdate(); }
            if (target != null)
            {
                history.CurrentRow = target;
                history.TableElement.ScrollToRow(target);
            }
            UpdateActions();
            ShowMessage(data.BlockReason ?? "القسط التالي   ·   " + PaymentContract.Month(data.Next.rd_fromDate) + "   ·   " + PaymentContract.Amount(data.Next.rd_amount));
        }

        private void FormatHistory(object sender, CellFormattingEventArgs e)
        {
            var cell = e.CellElement;
            var detail = cell.RowInfo.Tag as RentLicensesDetail;
            bool next = detail != null && contract != null && detail == contract.Next;
            bool paid = detail != null && detail.rd_isPaid == true && cell.ColumnInfo.Name == "status";
            cell.DrawFill = true;
            cell.BorderColor = next ? Color.FromArgb(166, 223, 210) : Border;
            cell.BorderGradientStyle = Telerik.WinControls.GradientStyles.Solid;
            cell.GradientStyle = Telerik.WinControls.GradientStyles.Solid;
            cell.BackColor = next ? Mint : cell.RowInfo.IsCurrent ? Color.FromArgb(225, 236, 251) : Color.White;
            cell.ForeColor = next ? Teal : paid ? Color.FromArgb(16, 116, 63) : Ink;
            cell.Font = next || paid ? Bold : Body;
        }

        private async void btnFind_Click(object sender, EventArgs e)
        {
            if (!canFind) return;
            using (var picker = new frmfindLicencesPayment())
            {
                picker.ShowDialog(this);
                if (!picker.found) return;
                ResetFilters();
                await RefreshContract(-1, picker.licID);
            }
        }

        private void btnAdd_Click(object sender, EventArgs e)
        {
            if (canAdd && contract != null && contract.Next != null) OpenPayment(contract.Next, true);
        }

        private void btnEdit_Click(object sender, EventArgs e)
        {
            if (canEdit && contract != null && contract.Active && Selected != null && Selected.rd_isPaid == true)
                OpenPayment(Selected, false);
        }

        private async void OpenPayment(RentLicensesDetail detail, bool adding)
        {
            int id = contract.Id;
            using (var dialog = new PaymentDialog(contract, detail, adding, lastCollector))
            {
                var result = dialog.ShowDialog(this);
                if (result == DialogResult.Abort) { await RefreshContract(id); return; }
                if (result != DialogResult.OK) return;
                if (adding) lastCollector = dialog.CollectorId;
                await RefreshContract(id, detail.rentLicencesDetailsID, "تم حفظ الدفعة بنجاح");
                if (adding && !IsDisposed && btnAdd.Enabled && btnAdd.Visible) btnAdd.Focus();
            }
        }

        private async void btnDelete_Click(object sender, EventArgs e)
        {
            var detail = Selected;
            if (!canDelete || contract == null || !contract.Active || detail == null || detail.rd_isPaid != true) return;
            if (MessageBox.Show(this, "حذف الوصل " + detail.rentLicPay_VouNo + " لشهر " + PaymentContract.Month(detail.rd_fromDate) +
                " وإعادة القسط إلى غير مدفوع؟", "حذف الوصل", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            int id = contract.Id;
            try
            {
                new LicenseRentalWorkflow().DeletePayment(detail.rentLicencesDetailsID, id, detail.payment_edited_Date);
                await RefreshContract(id, -1, "تم حذف الوصل");
            }
            catch (RentalChangedException ex) { MessageBox.Show(this, ex.Message); await RefreshContract(id); }
            catch (Exception ex) { ShowMessage(ex.Message, true); }
        }
    }
}
