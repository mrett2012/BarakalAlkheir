using System.Drawing;
using System.Windows.Forms;
using Telerik.WinControls.UI;
using static BarakalAlkheir.Lic.PaymentLayout;

namespace BarakalAlkheir.Lic
{
    partial class frmfindLicencesPayment
    {
        private RadTextBox txtVoucherNo, txtlicenseNo, txtlicenseLinkCode, txtcommercialName;
        private RadTextBox txtlicenseAutomatedNumber;
        private RadLabel lbllicenseAutomatedNumber;
        private RadGridView GView;
        private Label status;
        private Button btnOK, previous, next;

        private RadTextBox Filter()
        {
            var input = new RadTextBox { Font = Body, AutoSize = false, Dock = DockStyle.Fill,
                RightToLeft = RightToLeft.Yes, Margin = new Padding(5, 3, 5, 7) };
            input.TextChanged += (s, e) => ResetResults();
            input.KeyDown += (s, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                SearchPage(0);
            };
            return input;
        }

        private void InitializeComponent()
        {
            SuspendLayout();
            Name = "frmfindLicencesPayment";
            Text = "بحث عن وصل";
            BackColor = Color.White;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            MinimumSize = new Size(850, 440);
            ClientSize = new Size(1040, 580);
            var page = Rows(85, 0, 60);
            var filters = Line(-17, -17, -17, -17, -32, 105);
            filters.Padding = new Padding(10, 6, 10, 6);
            filters.BackColor = Pale;
            txtVoucherNo = Filter();
            txtlicenseNo = Filter();
            txtlicenseLinkCode = Filter();
            txtcommercialName = Filter();
            filters.Controls.Add(Field("رقم الوصل", txtVoucherNo), 0, 0);
            filters.Controls.Add(Field("رقم الرخصة", txtlicenseNo), 1, 0);
            filters.Controls.Add(Field("كود الربط", txtlicenseLinkCode), 2, 0);
            var automated = Rows(27, 0);
            lbllicenseAutomatedNumber = new RadLabel { Text = "الرقم الآلي", Dock = DockStyle.Fill, Font = Body,
                RightToLeft = RightToLeft.Yes, TextAlignment = ContentAlignment.MiddleRight };
            txtlicenseAutomatedNumber = Filter();
            txtlicenseAutomatedNumber.MaxLength = 50;
            automated.Controls.Add(lbllicenseAutomatedNumber, 0, 0);
            automated.Controls.Add(txtlicenseAutomatedNumber, 0, 1);
            filters.Controls.Add(automated, 3, 0);
            filters.Controls.Add(Field("الاسم التجاري", txtcommercialName), 4, 0);
            var find = Action("بحث", (s, e) => SearchPage(0), true);
            find.Margin = new Padding(5, 28, 5, 6);
            filters.Controls.Add(find, 5, 0);
            page.Controls.Add(filters, 0, 0);
            GView = Grid();
            GView.Margin = new Padding(14, 10, 14, 0);
            Column(GView, "voucher", "رقم الوصل", 105);
            Column(GView, "licence", "رقم الرخصة", 110);
            Column(GView, "link", "كود الربط", 110);
            Column(GView, "company", "الاسم التجاري", 230);
            Column(GView, "month", "شهر الإيجار", 110);
            Column(GView, "date", "تاريخ الوصل", 130);
            Column(GView, "amount", "المبلغ", 125);
            GView.CellDoubleClick += (s, e) => { if (e.Row is GridViewDataRowInfo) SelectReceipt(); };
            GView.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SelectReceipt(); } };
            page.Controls.Add(GView, 0, 1);
            var buttons = Line(105, 105, -100, 130, 100);
            buttons.Padding = new Padding(10, 5, 10, 5);
            previous = Action("السابق", (s, e) => SearchPage(currentPage - 1));
            next = Action("التالي", (s, e) => SearchPage(currentPage + 1));
            btnOK = Action("عرض الوصل", (s, e) => SelectReceipt(), true);
            status = Caption("");
            var cancel = Action("إغلاق", (s, e) => Close());
            CancelButton = cancel;
            buttons.Controls.Add(previous, 0, 0);
            buttons.Controls.Add(next, 1, 0);
            buttons.Controls.Add(status, 2, 0);
            buttons.Controls.Add(btnOK, 3, 0);
            buttons.Controls.Add(cancel, 4, 0);
            page.Controls.Add(buttons, 0, 2);
            Controls.Add(page);
            Load += frmfindLicences_Load;
            ResumeLayout(true);
        }
    }
}
