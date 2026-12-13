using System;
using System.Drawing;
using System.Windows.Forms;
using Telerik.WinControls.UI;
using static BarakalAlkheir.Lic.PaymentLayout;

namespace BarakalAlkheir.Lic
{
    partial class frmRentLicensePayment
    {
        private RadTextBox search;
        private RadTextBox licenceFilter, companyFilter, linkFilter, civilFilter, automatedFilter, unifiedFilter;
        private RadDropDownList governorate, area;
        private TableLayoutPanel filters, advanced;
        private Button clearFilters;
        private Label txtlicenseNo, txtrentLicenseNo, txtcommercialName, txtCustomerName, message, title, collector;
        private Button btnFindLicenses, btnFind, btnAdd, btnEdit, btnDelete, btnSelect, btnSearch, previous, next;
        private RadGridView history, results;

        private RadTextBox FilterBox(int maxLength = 50)
        {
            var input = new RadTextBox { Font = Body, AutoSize = false, Dock = DockStyle.Fill,
                RightToLeft = RightToLeft.Yes, MaxLength = maxLength, Margin = new Padding(5, 2, 5, 6) };
            input.KeyDown += SearchKeyDown;
            input.TextChanged += SearchChanged;
            return input;
        }

        private void InitializeComponent()
        {
            SuspendLayout();
            Name = "frmRentLicensePayment";
            Text = "تحصيل إيجار الرخص";
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            MinimumSize = new Size(850, 540);
            ClientSize = new Size(1100, 675);
            BackColor = Color.White;

            var page = Rows(67, 70, 0, 73, 56, 0, 38);
            page.RowStyles[2].SizeType = SizeType.AutoSize;
            var header = Line(203, -100, 89, 119, 135);
            header.BackColor = Teal;
            header.Padding = new Padding(10, 9, 10, 9);
            var caption = Caption(Text, Heading);
            caption.ForeColor = Color.White;
            search = new RadTextBox { Name = "search", Font = Body, Dock = DockStyle.Fill, AutoSize = false,
                NullText = "بحث شامل برقم العقد أو الاسم أو الرقم", ShowNullText = true, AccessibleName = "بحث شامل",
                RightToLeft = RightToLeft.Yes, Margin = new Padding(4, 7, 4, 7), TabIndex = 0 };
            search.KeyDown += SearchKeyDown;
            search.TextChanged += SearchChanged;
            btnSearch = Action("بحث", SearchClick);
            btnFindLicenses = Action("بحث متقدم", ToggleAdvanced);
            btnFind = Action("بحث عن وصل", btnFind_Click);
            btnFind.Visible = false;
            search.Enabled = btnSearch.Enabled = btnFindLicenses.Enabled = false;
            header.Controls.Add(caption, 0, 0);
            header.Controls.Add(search, 1, 0);
            header.Controls.Add(btnSearch, 2, 0);
            header.Controls.Add(btnFindLicenses, 3, 0);
            header.Controls.Add(btnFind, 4, 0);
            page.Controls.Add(header, 0, 0);

            filters = Line(-16, -32, -16, -18, -18, 122);
            filters.Enabled = false;
            filters.Padding = new Padding(10, 2, 10, 2);
            licenceFilter = FilterBox();
            companyFilter = FilterBox(100);
            linkFilter = FilterBox();
            civilFilter = FilterBox();
            automatedFilter = FilterBox();
            filters.Controls.Add(Field("رقم الرخصة", licenceFilter), 0, 0);
            filters.Controls.Add(Field("الاسم التجاري", companyFilter), 1, 0);
            filters.Controls.Add(Field("الرابط", linkFilter), 2, 0);
            filters.Controls.Add(Field("الرقم المدني", civilFilter), 3, 0);
            filters.Controls.Add(Field("الرقم الآلي", automatedFilter), 4, 0);
            clearFilters = Action("مسح الفلاتر", (s, e) => { ResetFilters(); licenceFilter.Focus(); });
            clearFilters.Margin = new Padding(4, 27, 4, 5);
            filters.Controls.Add(clearFilters, 5, 0);
            page.Controls.Add(filters, 0, 1);

            advanced = Line(100, -30, 95, -35, 90, -35);
            advanced.Visible = false;
            advanced.Height = 54;
            advanced.MaximumSize = new Size(0, 54);
            advanced.Padding = new Padding(12, 3, 12, 3);
            governorate = new RadDropDownList { Font = Body, Anchor = AnchorStyles.Left | AnchorStyles.Right };
            area = new RadDropDownList { Font = Body, Anchor = AnchorStyles.Left | AnchorStyles.Right };
            governorate.DropDownStyle = area.DropDownStyle = Telerik.WinControls.RadDropDownStyle.DropDownList;
            governorate.SelectedIndexChanged += GovernorateChanged;
            area.SelectedIndexChanged += SearchChanged;
            unifiedFilter = FilterBox();
            unifiedFilter.AccessibleName = "الرقم الموحد";
            unifiedFilter.Margin = new Padding(5, 8, 5, 8);
            advanced.Controls.Add(Caption("الرقم الموحد"), 0, 0);
            advanced.Controls.Add(unifiedFilter, 1, 0);
            advanced.Controls.Add(Caption("المحافظة"), 2, 0);
            advanced.Controls.Add(governorate, 3, 0);
            advanced.Controls.Add(Caption("المنطقة"), 4, 0);
            advanced.Controls.Add(area, 5, 0);
            page.Controls.Add(advanced, 0, 2);

            var identity = Line(-17, -17, -36, -30);
            identity.BackColor = Pale;
            identity.Padding = new Padding(12, 7, 12, 7);
            txtlicenseNo = Caption("—", Bold);
            txtrentLicenseNo = Caption("—", Bold);
            txtcommercialName = Caption("—", Bold);
            txtCustomerName = Caption("—", Bold);
            identity.Controls.Add(Field("رقم الرخصة", txtlicenseNo), 0, 0);
            identity.Controls.Add(Field("رقم العقد", txtrentLicenseNo), 1, 0);
            identity.Controls.Add(Field("الاسم التجاري", txtcommercialName), 2, 0);
            identity.Controls.Add(Field("العميل", txtCustomerName), 3, 0);
            page.Controls.Add(identity, 0, 3);

            var actions = Line(-100, 112, 105, 125, 125, 170);
            actions.Padding = new Padding(12, 4, 12, 4);
            title = Caption("سجل الأقساط", Heading);
            btnSelect = Action("اختيار العقد", SelectContract, true);
            previous = Action("السابق", (s, e) => SearchPage(resultPage - 1));
            next = Action("التالي", (s, e) => SearchPage(resultPage + 1));
            previous.Visible = next.Visible = false;
            btnEdit = Action("تعديل الوصل", btnEdit_Click);
            btnDelete = Action("حذف الوصل", btnDelete_Click);
            btnDelete.ForeColor = Danger;
            btnAdd = Action("＋ تسجيل دفعة", btnAdd_Click, true);
            btnSelect.Visible = btnEdit.Visible = btnDelete.Visible = btnAdd.Visible = false;
            actions.Controls.Add(title, 0, 0);
            actions.Controls.Add(previous, 1, 0);
            actions.Controls.Add(next, 2, 0);
            actions.Controls.Add(btnDelete, 3, 0);
            actions.Controls.Add(btnEdit, 4, 0);
            var primary = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4, 5, 4, 5), Margin = Padding.Empty };
            primary.Controls.Add(btnAdd);
            primary.Controls.Add(btnSelect);
            actions.Controls.Add(primary, 5, 0);
            page.Controls.Add(actions, 0, 4);

            var body = new Panel { Dock = DockStyle.Fill, Margin = new Padding(16, 0, 16, 0) };
            history = Grid();
            history.Name = "history";
            Column(history, "month", "شهر الإيجار", 170);
            Column(history, "amount", "المبلغ", 185);
            Column(history, "status", "الحالة", 185);
            Column(history, "voucher", "رقم الوصل", 170);
            Column(history, "date", "تاريخ الوصل", 185);
            history.CellFormatting += FormatHistory;
            history.CurrentRowChanged += (s, e) => UpdateActions();
            history.SizeChanged += (s, e) =>
            {
                if (history.Visible && history.CurrentRow != null && !history.Disposing)
                    history.TableElement.ScrollToRow(history.CurrentRow);
            };
            results = Grid();
            results.Visible = false;
            Column(results, "licence", "رقم الرخصة", 125);
            Column(results, "contract", "رقم العقد", 110);
            Column(results, "company", "الاسم التجاري", 235);
            Column(results, "customer", "العميل", 200);
            Column(results, "automated", "الرقم الآلي", 140);
            Column(results, "link", "كود الربط", 115);
            results.CellDoubleClick += (s, e) => { if (e.Row is GridViewDataRowInfo) SelectContract(s, e); };
            results.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SelectContract(s, e); } };
            body.Controls.Add(history);
            body.Controls.Add(results);
            page.Controls.Add(body, 0, 5);
            message = Caption("ابحث عن رخصة أو عقد لعرض الأقساط");
            message.Margin = new Padding(16, 0, 16, 0);
            var footer = Line(-100, 0);
            footer.ColumnStyles[1].SizeType = SizeType.AutoSize;
            collector = Caption("");
            collector.AutoSize = true;
            collector.MaximumSize = new Size(280, 38);
            collector.Margin = new Padding(16, 0, 8, 0);
            footer.Controls.Add(message, 0, 0);
            footer.Controls.Add(collector, 1, 0);
            page.Controls.Add(footer, 0, 6);
            Controls.Add(page);
            Load += frmRentLicensePayment_Load;
            ResumeLayout(true);
        }
    }
}
