using System;
using System.Drawing;
using System.Windows.Forms;
using Telerik.WinControls.UI;
using static BarakalAlkheir.Lic.PaymentLayout;

namespace BarakalAlkheir.Lic
{
    partial class PaymentDialog
    {
        private Label licence, customer, txtrentLicPay_ForDate, txtrentLicPay_Amount, validation;
        private TextBox txtrentLicPay_VouNo;
        private DateTimePicker txtrentLicPay_PaymentDate;
        private RadDropDownList cmbMandoub;
        private Button save;
        private ErrorProvider errors;

        protected override void Dispose(bool disposing)
        {
            if (disposing && errors != null) errors.Dispose();
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            SuspendLayout();
            Name = "PaymentDialog";
            Text = "تسجيل دفعة";
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            ClientSize = new Size(540, 474);
            BackColor = Color.White;
            Padding = new Padding(18, 10, 18, 14);
            errors = new ErrorProvider { ContainerControl = this, BlinkStyle = ErrorBlinkStyle.NeverBlink };

            var page = Rows(43, 68, 87, 80, 77, 0, 55);
            var heading = Line(-50, -50);
            var caption = Caption(adding ? "تسجيل دفعة" : "تعديل الوصل", Heading);
            caption.ForeColor = Teal;
            heading.Controls.Add(caption, 0, 0);
            heading.Controls.Add(Caption("رقم العقد   " + (contractNumber ?? "—"), Bold), 1, 0);
            page.Controls.Add(heading, 0, 0);
            var summary = Line(-40, -60);
            licence = Caption("", Bold);
            customer = Caption("", Bold);
            summary.Controls.Add(Field("رقم الرخصة", licence), 0, 0);
            summary.Controls.Add(Field("العميل", customer), 1, 0);
            page.Controls.Add(summary, 0, 1);

            var charge = Line(-50, -50);
            charge.BackColor = Mint;
            charge.Padding = new Padding(12, 7, 12, 7);
            txtrentLicPay_ForDate = Caption("", Heading);
            txtrentLicPay_Amount = Caption("", Heading);
            txtrentLicPay_Amount.ForeColor = txtrentLicPay_ForDate.ForeColor = Teal;
            charge.Controls.Add(Field("شهر الإيجار", txtrentLicPay_ForDate), 0, 0);
            charge.Controls.Add(Field("المبلغ", txtrentLicPay_Amount), 1, 0);
            page.Controls.Add(charge, 0, 2);

            var inputs = Line(-50, -50);
            inputs.Padding = new Padding(0, 10, 0, 0);
            txtrentLicPay_VouNo = new TextBox { Font = Body, Dock = DockStyle.Top, RightToLeft = RightToLeft.Yes,
                Margin = new Padding(22, 5, 6, 0) };
            txtrentLicPay_PaymentDate = new DateTimePicker { Font = Body, Dock = DockStyle.Top,
                RightToLeft = RightToLeft.No, Margin = new Padding(22, 5, 6, 0),
                Format = DateTimePickerFormat.Custom, CustomFormat = AppDateFormat.PickerFormat };
            txtrentLicPay_PaymentDate.ValueChanged += (s, e) => UpdatePaymentDateFormat();
            inputs.Controls.Add(Field("رقم الوصل", txtrentLicPay_VouNo), 0, 0);
            inputs.Controls.Add(Field("تاريخ الوصل", txtrentLicPay_PaymentDate), 1, 0);
            page.Controls.Add(inputs, 0, 3);
            cmbMandoub = new RadDropDownList { Font = Body, Dock = DockStyle.Top, RightToLeft = RightToLeft.Yes,
                AutoCompleteMode = AutoCompleteMode.SuggestAppend, Margin = new Padding(22, 5, 6, 0) };
            page.Controls.Add(Field("المندوب", cmbMandoub), 0, 4);
            validation = Caption("");
            validation.ForeColor = Danger;
            page.Controls.Add(validation, 0, 5);

            var actions = Line(-60, -40);
            save = Action("حفظ", (s, e) => Save(), true);
            var cancel = Action("إلغاء", (s, e) => DialogResult = DialogResult.Cancel);
            CancelButton = cancel;
            actions.Controls.Add(save, 0, 0);
            actions.Controls.Add(cancel, 1, 0);
            page.Controls.Add(actions, 0, 6);
            Controls.Add(page);
            ResumeLayout(true);
        }
    }
}
