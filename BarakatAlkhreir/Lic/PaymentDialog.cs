using System;
using System.Windows.Forms;
using BarakalAlkheir.components;
using BarakalAlkheir.Model;
using Telerik.WinControls.UI;

namespace BarakalAlkheir.Lic
{
    internal partial class PaymentDialog : RadForm
    {
        private readonly int rentalId;
        private readonly string contractNumber;
        private readonly RentLicensesDetail detail;
        private readonly bool adding;
        private bool saving, ready;
        internal int CollectorId { get; private set; }

        internal PaymentDialog(PaymentContract contract, RentLicensesDetail detail, bool adding, int lastCollector)
        {
            this.detail = detail;
            this.adding = adding;
            rentalId = contract.Id;
            contractNumber = contract.Number;
            InitializeComponent();
            Text = adding ? "تسجيل دفعة" : "تعديل الوصل";
            licence.Text = contract.Licence ?? "—";
            customer.Text = contract.Customer ?? "—";
            txtrentLicPay_ForDate.Text = PaymentContract.Month(detail.rd_fromDate);
            txtrentLicPay_Amount.Text = PaymentContract.Amount(detail.rd_amount);
            txtrentLicPay_VouNo.Text = adding ? "" : detail.rentLicPay_VouNo;
            DateTime? date = adding ? DateTime.Today : detail.rentLicPay_PaymentDate;
            txtrentLicPay_PaymentDate.ShowCheckBox = !date.HasValue;
            txtrentLicPay_PaymentDate.Value = date ?? DateTime.Today;
            txtrentLicPay_PaymentDate.Checked = date.HasValue;
            UpdatePaymentDateFormat();
            save.Enabled = false;
            FormLoading.Attach(this, async (s, e) =>
            {
                await PublicClass.bindMandoubAsync(cmbMandoub);
                int collector = adding ? lastCollector : detail.rentLicPay_mandoubID ?? -1;
                cmbMandoub.SelectedIndex = 0;
                for (int i = 1; i < cmbMandoub.Items.Count; i++)
                    if (Convert.ToInt32(cmbMandoub.Items[i].Value) == collector)
                    {
                        cmbMandoub.SelectedIndex = i;
                        break;
                    }
                ready = save.Enabled = true;
                txtrentLicPay_VouNo.Focus();
            });
        }

        private void UpdatePaymentDateFormat()
        {
            txtrentLicPay_PaymentDate.CustomFormat = txtrentLicPay_PaymentDate.Checked ? AppDateFormat.PickerFormat : " ";
        }

        private void Invalid(Control input, string text)
        {
            errors.SetIconAlignment(input, ErrorIconAlignment.MiddleLeft);
            errors.SetError(input, text);
            validation.Text = text;
            input.Focus();
        }

        private void Save()
        {
            if (!ready || saving || DialogResult != DialogResult.None) return;
            validation.Text = "";
            errors.Clear();
            if (txtrentLicPay_VouNo.Text.Length > 50)
            {
                Invalid(txtrentLicPay_VouNo, "رقم الوصل يجب ألا يتجاوز 50 حرفاً");
                return;
            }
            if (!txtrentLicPay_PaymentDate.Checked)
            {
                Invalid(txtrentLicPay_PaymentDate, "يرجى إدخال تاريخ الوصل الصحيح");
                return;
            }
            int collector;
            if (cmbMandoub.SelectedIndex <= 0 || !int.TryParse(Convert.ToString(cmbMandoub.SelectedValue), out collector)
                || collector <= 0 || cmbMandoub.Text != cmbMandoub.SelectedItem.Text)
            {
                Invalid(cmbMandoub, "يرجى اختيار المندوب من القائمة");
                return;
            }
            saving = true;
            save.Enabled = false;
            try
            {
                new LicenseRentalWorkflow().SavePayment(adding ? -1 : detail.rentLicencesDetailsID,
                    rentalId, detail.rentLicencesDetailsID, LicenseRentalRules.Amount(detail.rd_amount),
                    txtrentLicPay_VouNo.Text, txtrentLicPay_PaymentDate.Value.Date, collector,
                    adding ? null : detail.payment_edited_Date);
                CollectorId = collector;
                DialogResult = DialogResult.OK;
            }
            catch (RentalChangedException ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.Abort;
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
            finally
            {
                saving = false;
                save.Enabled = DialogResult == DialogResult.None;
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.S))
            {
                Save();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
