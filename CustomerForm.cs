using System.Drawing.Printing;
using System.Text.RegularExpressions;

namespace TailorShop;

public partial class CustomerForm : Form {
    private readonly Customer _customer;
    private Order _order;
    private readonly bool _isNew;
    private readonly Dictionary<string, FlowLayoutPanel> _sectionPanels = new();

    // Counts stock rows as they are built so each restores its own saved sale.
    private int _stockRowsBuilt;

    // Print state
    private string _printSection = "";
    private List<(string Field, string Value)> _printRows = new();

    public CustomerForm(Customer? customer, Order? order = null) {
        _isNew = customer == null;
        _customer = customer ?? new Customer();
        _order = order ?? new Order { CustomerId = _customer.Id };
        InitializeComponent();
        Theme.FitToScreen(this);
        Theme.UseAppIcon(this);

        lblHeader.Text = _isNew ? "✂  New Customer" : $"✂  Edit: {_customer.Name}";
        Text = _isNew ? "New Customer — National Tailor" : $"Edit: {_customer.Name}";

        foreach (var section in Database.DefaultFields.Keys)
            tabControl.TabPages.Add(BuildMeasurementTab(section));

        txtSerial.Text = _customer.SerialNumber ?? "";
        txtName.Text = _customer.Name;
        txtPhone.Text = _customer.Phone ?? "";
        txtAddress.Text = _customer.Address ?? "";
        txtNotes.Text = _customer.Notes ?? "";

        btnSave.Click += BtnSave_Click;
        tabControl.DrawItem += TabControl_DrawItem;
        AcceptButton = btnSave;

        Theme.RoundCorners(btnSave, 6);
        Theme.RoundCorners(btnCancel, 6);
        Theme.ApplyLightHover(btnCancel);
        Theme.SetIcon(btnSave, Theme.Glyph.Save);
        Theme.SetIcon(btnCancel, Theme.Glyph.Cancel);
        Theme.PaintFieldBorders(tabInfo, txtSerial, txtName, txtPhone, txtAddress, txtNotes);
        panelHeader.Controls.Add(Theme.AccentDivider(DockStyle.Bottom));

        // Save / Cancel in a flow of AutoSize buttons. This form was designed at 150%, so on
        // a 100% screen the designer shrinks the buttons more than the text and they
        // clipped to "Save" (icon pushed under the text) and "Canc".
        var bottomBar = new FlowLayoutPanel {
            Dock = DockStyle.Fill,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(Px(10), Px(8), Px(10), Px(4))
        };
        foreach (var (btn, minWidth) in new[] { (btnSave, 155), (btnCancel, 90) }) {
            panelBottom.Controls.Remove(btn);
            FitToolbarButton(btn, minWidth, 34);
            bottomBar.Controls.Add(btn);
        }
        panelBottom.Controls.Add(bottomBar);
        panelBottom.Controls.Add(Theme.AccentDivider(DockStyle.Top));
        Shown += (_, _) => Theme.CenterButtons(this);
    }

    // ── Tab Strip (owner-drawn so it follows the theme, not the OS default) ────

    private void TabControl_DrawItem(object? sender, DrawItemEventArgs e) {
        var tab = tabControl.TabPages[e.Index];
        var selected = e.Index == tabControl.SelectedIndex;
        var back = selected ? Theme.DarkGrey : Theme.NormalGrey;
        var fore = selected ? Theme.TextOnDark : Theme.TextOnNormal;

        using var backBrush = new SolidBrush(back);
        e.Graphics.FillRectangle(backBrush, e.Bounds);
        TextRenderer.DrawText(e.Graphics, tab.Text, tabControl.Font, e.Bounds, fore,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    // ── Measurement Tab ───────────────────────────────────────────────────────

    private TabPage BuildMeasurementTab(string section) {
        bool isPos = section == "Point Of Sale";
        var tab = new TabPage(section) { BackColor = Theme.NormalGrey };

        // Scrollable field area
        var scroll = new FlowLayoutPanel {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Theme.NormalGrey,
            Padding = new Padding(0, 10, 0, 10)
        };
        _sectionPanels[section] = scroll;
        tab.Controls.Add(scroll);

        Action? posRelayout = null;

        // Bottom toolbar: a flow of AutoSize buttons, so at 125%/150% Windows scaling
        // the text + icon never get clipped ("New" with its icon pushed down).
        var toolbar = new FlowLayoutPanel {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            BackColor = Theme.DarkGrey,
            Padding = new Padding(Px(8), Px(6), Px(8), Px(6))
        };

        var btnAddField = new Button {
            Text = "Add Field",
            BackColor = Theme.NormalGrey,
            ForeColor = Theme.TextOnNormal,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        FitToolbarButton(btnAddField, 130, 32);
        btnAddField.FlatAppearance.BorderSize = 0;
        Theme.ApplyLightHover(btnAddField);
        Theme.SetIcon(btnAddField, Theme.Glyph.Add);
        btnAddField.Click += (_, _) => {
            if (isPos) {
                var newDef = new FieldDef { Name = "", ValuePlaceholder = "Amount...", UnitLabel = "Rs", Numeric = true };
                AddFieldRow(section, newDef, "", Array.Empty<string>(), onChanged: () => RecalculatePos(section));
                RepositionPosSpecialRows(section);
                RecalculatePos(section);
                posRelayout?.Invoke();
            }
            else {
                AddFieldRow(section, new FieldDef { Name = "" }, "", Array.Empty<string>());
            }
        };
        Theme.RoundCorners(btnAddField, 6);

        var btnPrint = new Button {
            Text = "Print",
            BackColor = Theme.NormalGrey,
            ForeColor = Theme.TextOnNormal,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        FitToolbarButton(btnPrint, 90, 32);
        btnPrint.FlatAppearance.BorderSize = 0;
        Theme.ApplyLightHover(btnPrint);
        Theme.SetIcon(btnPrint, Theme.Glyph.Print);
        btnPrint.Click += (_, _) => PrintSection(section);
        Theme.RoundCorners(btnPrint, 6);

        toolbar.Controls.Add(btnAddField);
        toolbar.Controls.Add(btnPrint);

        Button? btnNewSlip = null;
        if (isPos) {
            btnNewSlip = new Button {
                Text = "New Slip",
                BackColor = Theme.DarkGold,
                ForeColor = Theme.TextOnGold,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Visible = false
            };
            FitToolbarButton(btnNewSlip, 110, 32);
            btnNewSlip.FlatAppearance.BorderSize = 0;
            btnNewSlip.FlatAppearance.MouseOverBackColor = Theme.Hover(Theme.DarkGold);
            Theme.SetIcon(btnNewSlip, Theme.Glyph.Add);
            btnNewSlip.Click += (_, _) => StartNewSlip();
            Theme.RoundCorners(btnNewSlip, 6);
            toolbar.Controls.Add(btnNewSlip);
        }

        tab.Controls.Add(toolbar);

        if (isPos)
            foreach (var past in Database.GetOrdersForCustomer(_customer.Id).Where(o => o.Id != _order.Id)) {
                var pastPos = past.ForSection(section);
                if (pastPos.Count == 0) continue;
                scroll.Controls.Add(BuildHistoryBar(section, past, pastPos));
            }

        // Load fields
        var existing = _order.ForSection(section);
        if (isPos) {
            var curLabel = _order.Id != 0 && DateTime.TryParse(_order.CreatedAt, out var curDt)
                ? $"{curDt:dd MMM yyyy}  (Current Slip)"
                : "Current Slip";
            var (curOuter, _, curInner, curRelayout) = BuildCollapsibleBar(scroll, curLabel, startExpanded: true);
            scroll.Controls.Add(curOuter);
            _sectionPanels[section] = curInner;
            posRelayout = curRelayout;

            BuildPosFields(curInner, section, existing, () => { RecalculatePos(section); curRelayout(); }, Theme.DarkGrey);
            curRelayout();

            // Always offered; StartNewSlip itself guards against losing an unsaved slip.
            btnNewSlip!.Visible = true;
        }
        else if (existing.Count > 0) {
            var defsByName = Database.DefaultFields.TryGetValue(section, out var defs)
                ? defs.ToDictionary(d => d.Name)
                : new Dictionary<string, FieldDef>();
            foreach (var m in existing) {
                var def = defsByName.TryGetValue(m.FieldName, out var d) ? d : new FieldDef { Name = m.FieldName };
                var selected = m.SelectedOptions?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();
                AddFieldRow(section, def, m.Value ?? "", selected, scrollIntoView: false, quantity: m.Quantity);
            }
        }
        else {
            foreach (var f in Database.DefaultFields[section])
                AddFieldRow(section, f, "", Array.Empty<string>(), scrollIntoView: false);
        }

        return tab;
    }

    // ── Field Row ─────────────────────────────────────────────────────────────

    private Panel AddFieldRow(string section, FieldDef def, string value, string[] selectedOptions,
        bool scrollIntoView = true, Action? onChanged = null, string? quantity = null,
        bool removable = true, object? rowTag = null) =>
        AddFieldRowCore(_sectionPanels[section], def, value, selectedOptions, scrollIntoView, onChanged, quantity, removable, rowTag);

    private Panel AddFieldRowCore(FlowLayoutPanel panel, FieldDef def, string value, string[] selectedOptions,
        bool scrollIntoView = true, Action? onChanged = null, string? quantity = null,
        bool removable = true, object? rowTag = null, Color? accent = null) {
        bool showValue = def.Kind is FieldKind.Text or FieldKind.Both;
        bool showCheckboxes = def.Kind is FieldKind.Checkbox or FieldKind.Both;

        var row = new Panel { Height = Px(58), Margin = new Padding(0, 0, 0, 6), BackColor = Theme.NormalGrey, Tag = rowTag };
        var bordered = new List<Control>();

        int cursorX = 12;

        var txtField = new TextBox {
            Text = def.Name,
            Tag = "field",
            AutoSize = false,
            Location = new Point(cursorX, RowFieldTop + 1),
            Width = Px(190),
            Height = RowFieldHeight - 2, // fills the painted band so the ink has room
            Font = new Font("Urdu Typesetting", 12f),
            ForeColor = Theme.TextOnNormal,
            RightToLeft = RightToLeft.Yes,
            TextAlign = HorizontalAlignment.Center,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.NormalGrey,
            PlaceholderText = "Field ka naam..."
        };
        Theme.CenterUrduInk(txtField);
        row.Controls.Add(txtField);
        bordered.Add(txtField);
        cursorX += txtField.Width + 12;

        ComboBox? stockCombo = null;
        TextBox? qtyBox = null;
        var customStockName = selectedOptions.Length > 0 ? selectedOptions[0] : null;
        if (def.Name == SuitPurchaseFieldName) {
            stockCombo = new ComboBox {
                Tag = StockComboTag,
                Location = new Point(cursorX, RowFieldTop + 1),
                Size = new Size(Px(200), RowFieldHeight - 2),
                Font = new Font("Segoe UI", 9.5f),
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = RowFieldHeight - 8,
                BackColor = Theme.NormalGrey,
                ForeColor = Theme.TextOnNormal,
                DisplayMember = nameof(StockItem.Display)
            };

            stockCombo.DrawItem += (_, de) => {
                de.DrawBackground();
                if (de.Index < 0) return;

                var item = stockCombo.Items[de.Index];
                var text = item is StockItem si ? si.Display : item?.ToString() ?? "";
                var fore = (de.State & DrawItemState.Selected) == DrawItemState.Selected
                    ? Theme.TextOnWhite
                    : Theme.TextOnNormal;

                TextRenderer.DrawText(de.Graphics!, text, stockCombo.Font,
                    Rectangle.Inflate(de.Bounds, -4, 0), fore,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                de.DrawFocusRectangle();
            };

            // Rows for this field can repeat, so each one restores the sale at its own position.
            var priorSale = _order.Id == 0
                ? null
                : Database.GetStockSales()
                    .Where(x => x.OrderId == _order.Id)
                    .OrderBy(x => x.Id)
                    .Skip(_stockRowsBuilt)
                    .FirstOrDefault();
            _stockRowsBuilt++;

            stockCombo.Items.Add(StockNonePlaceholder);
            stockCombo.SelectedIndex = 0;
            foreach (var stockItem in Database.GetStockItems()) {
                var at = stockCombo.Items.Add(stockItem);
                if (priorSale?.StockItemId == stockItem.Id) stockCombo.SelectedIndex = at;
            }
            stockCombo.Items.Add(StockOtherOption);

            stockCombo.SelectedIndexChanged += (_, _) => {
                if (stockCombo.SelectedItem == null) return;
                if (ReferenceEquals(stockCombo.SelectedItem, StockOtherOption)) {
                    if (stockCombo.DropDownStyle == ComboBoxStyle.DropDown) return;
                    void Switch() {
                        stockCombo.DropDownStyle = ComboBoxStyle.DropDown;
                        stockCombo.Text = "";
                        stockCombo.Focus();
                    }
                    if (stockCombo.IsHandleCreated) stockCombo.BeginInvoke(Switch);
                    else Switch();
                } else {
                    stockCombo.DropDownStyle = ComboBoxStyle.DropDownList;
                }
            };

            var wasOther = priorSale == null && !string.IsNullOrEmpty(customStockName);
            if (wasOther) {
                stockCombo.DropDownStyle = ComboBoxStyle.DropDown;
                stockCombo.SelectedItem = StockOtherOption;
                stockCombo.Text = customStockName;
                stockCombo.HandleCreated += (_, _) => stockCombo.BeginInvoke(() => stockCombo.Text = customStockName);
            }

            row.Controls.Add(stockCombo);
            bordered.Add(stockCombo);
            cursorX += stockCombo.Width + 12;
        }

        if (def.HasQuantity) {
            var txtQty = new TextBox {
                Text = quantity ?? "",
                Tag = "qty",
                Location = new Point(cursorX, BandCentre - LatinInkCentre),
                Width = Px(56),
                Font = ValueFont,
                BorderStyle = BorderStyle.None,
                BackColor = Theme.NormalGrey,
                ForeColor = Theme.TextOnNormal,
                TextAlign = HorizontalAlignment.Center,
                PlaceholderText = "Qty..."
            };
            txtQty.KeyPress += (_, e) => { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true; };
            if (onChanged != null) txtQty.TextChanged += (_, _) => onChanged();
            row.Controls.Add(txtQty);
            bordered.Add(txtQty);
            qtyBox = txtQty;
            cursorX += txtQty.Width + 4;

            var lblX = new Label {
                Text = "×",
                Location = new Point(cursorX, RowFieldTop + 10),
                AutoSize = true,
                ForeColor = Theme.TextOnNormal,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            row.Controls.Add(lblX);
            cursorX += lblX.Width + 4;
        }

        if (showValue) {
            var txtVal = new TextBox {
                Text = value,
                Tag = "value",
                Location = new Point(cursorX, BandCentre - LatinInkCentre),
                Width = Px(def.ValueWidth > 0 ? def.ValueWidth : 90),
                Font = ValueFont,
                BorderStyle = BorderStyle.None,
                BackColor = Theme.NormalGrey,
                ForeColor = Theme.TextOnNormal,
                RightToLeft = def.RightToLeft ? RightToLeft.Yes : RightToLeft.No,
                TextAlign = def.RightToLeft ? HorizontalAlignment.Right : HorizontalAlignment.Center,
                PlaceholderText = def.ValuePlaceholder
            };
            if (def.Numeric) {
                txtVal.KeyPress += (_, e) => {
                    if (char.IsControl(e.KeyChar) || char.IsDigit(e.KeyChar)) return;
                    if (e.KeyChar == '.' && !txtVal.Text.Contains('.')) return;
                    e.Handled = true;
                };
            }
            if (onChanged != null) txtVal.TextChanged += (_, _) => onChanged();

            Label lblIn;
            if (def.ValueOptions.Length > 0) {
                const string otherOption = "Other";
                txtVal.Visible = false;
                row.Controls.Add(txtVal);

                var cmbVal = new ComboBox {
                    Location = new Point(cursorX, RowFieldTop + 1),
                    Size = new Size(Px(110), RowFieldHeight - 2),
                    Font = ValueFont,
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Theme.NormalGrey,
                    ForeColor = Theme.TextOnNormal
                };
                cmbVal.Items.AddRange(def.ValueOptions);

                var isOther = !string.IsNullOrEmpty(value) && !def.ValueOptions.Contains(value);

                cmbVal.SelectedIndexChanged += (_, _) => {
                    if (cmbVal.SelectedItem == null) return;
                    if (Equals(cmbVal.SelectedItem, otherOption)) {
                        if (cmbVal.DropDownStyle == ComboBoxStyle.DropDown) return;
                        void Switch() {
                            cmbVal.DropDownStyle = ComboBoxStyle.DropDown;
                            cmbVal.Text = "";
                            cmbVal.Focus();
                        }
                        if (cmbVal.IsHandleCreated) cmbVal.BeginInvoke(Switch);
                        else Switch();
                    } else {
                        cmbVal.DropDownStyle = ComboBoxStyle.DropDownList;
                        txtVal.Text = cmbVal.SelectedItem.ToString() ?? "";
                    }
                };
                cmbVal.TextChanged += (_, _) => {
                    if (cmbVal.DropDownStyle != ComboBoxStyle.DropDown) return;
                    txtVal.Text = cmbVal.Text.Trim();
                };

                if (isOther) {
                    cmbVal.DropDownStyle = ComboBoxStyle.DropDown;
                    cmbVal.SelectedItem = otherOption;
                    cmbVal.Text = value;
                    cmbVal.HandleCreated += (_, _) => cmbVal.BeginInvoke(() => cmbVal.Text = value);
                } else {
                    cmbVal.SelectedItem = value.Length > 0 ? value : null;
                }

                row.Controls.Add(cmbVal);
                bordered.Add(cmbVal);
                cursorX += cmbVal.Width + 8;

                lblIn = new Label {
                    Text = def.UnitLabel,
                    Location = new Point(cursorX, RowFieldTop + 12),
                    AutoSize = true,
                    ForeColor = Theme.TextOnNormal,
                    Font = new Font("Segoe UI", 8.5f)
                };
                row.Controls.Add(lblIn);
            } else {
                row.Controls.Add(txtVal);
                bordered.Add(txtVal);
                cursorX += txtVal.Width + 4;

                lblIn = new Label {
                    Text = def.UnitLabel,
                    Location = new Point(cursorX, RowFieldTop + 12),
                    AutoSize = true,
                    ForeColor = Theme.TextOnNormal,
                    Font = new Font("Segoe UI", 8.5f)
                };
                row.Controls.Add(lblIn);
            }
            cursorX += lblIn.Width + 16;

            if (stockCombo != null) {
                var priceBox = txtVal;
                stockCombo.SelectedIndexChanged += (_, _) => {
                    if (stockCombo.SelectedItem is not StockItem picked) return;
                    priceBox.Text = picked.RetailPrice.ToString("0.##");
                    if (qtyBox != null && string.IsNullOrWhiteSpace(qtyBox.Text)) qtyBox.Text = "1";
                };
            }
        }

        if (showCheckboxes) {
            foreach (var opt in def.Options) {
                var cb = new UrduChip {
                    Text = opt,
                    Checked = selectedOptions.Contains(opt),
                    AutoSize = false,
                    Height = RowFieldHeight - 2,
                    TextAlign = ContentAlignment.MiddleCenter,
                    Font = Theme.UrduFont,
                    Location = new Point(cursorX, RowFieldTop + 1)
                };
                // Rows with 4+ options (e.g. سلائی، بٹن) use slimmer chips so the whole row still
                // fits a small laptop window instead of pushing the last chip and the ✖ off-screen.
                var compact = def.Options.Length >= 4;
                cb.Width = Math.Max(Px(compact ? 64 : 95),
                                    TextRenderer.MeasureText(opt, Theme.UrduFont).Width + (compact ? 28 : 52));
                cb.FlatAppearance.BorderSize = 0;
                cb.FlatAppearance.CheckedBackColor = Theme.DeleteAccent;
                cb.FlatAppearance.MouseOverBackColor = Theme.DarkGrey;
                void UpdateCbColors() {
                    cb.BackColor = cb.Checked ? Theme.DeleteAccent : Theme.NormalGrey;
                    cb.ForeColor = cb.Checked ? Theme.TextOnDeleteAccent : Theme.TextOnNormal;
                }
                UpdateCbColors();
                cb.CheckedChanged += (_, _) => UpdateCbColors();
                cb.MouseEnter += (_, _) => cb.ForeColor = Theme.TextOnDark;
                cb.MouseLeave += (_, _) => UpdateCbColors();
                row.Controls.Add(cb);
                bordered.Add(cb);
                cursorX += cb.Width + 10;
            }
        }

        if (removable) {
            var btnRemove = new Button {
                Location = new Point(cursorX, RowFieldTop + 4),
                Size = new Size(Px(30), Px(30)),
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.DeleteAccent,
                ForeColor = Theme.TextOnDeleteAccent,
                Cursor = Cursors.Hand,
                TabStop = false
            };
            btnRemove.FlatAppearance.BorderSize = 0;
            btnRemove.FlatAppearance.MouseOverBackColor = Theme.AlertRed;
            Theme.SetIcon(btnRemove, Theme.Glyph.Close, 13);
            new ToolTip().SetToolTip(btnRemove, "Ye field hatayein");
            Theme.RoundCorners(btnRemove, Px(15));
            btnRemove.Click += (_, _) => {
                panel.Controls.Remove(row);
                row.Dispose();
                onChanged?.Invoke();
            };
            row.Controls.Add(btnRemove);
            cursorX += btnRemove.Width + 12;
        }

        // "+" adds another row of the same kind (e.g. two stitching rates on one bill).
        if (def.Name == SuitPurchaseFieldName || def.Name == SuitStitchingFieldName) {
            var btnDuplicate = new Button {
                Location = new Point(cursorX, RowFieldTop + 4),
                Size = new Size(Px(30), Px(30)),
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.DarkGold,
                ForeColor = Theme.TextOnGold,
                Cursor = Cursors.Hand,
                TabStop = false
            };
            btnDuplicate.FlatAppearance.BorderSize = 0;
            btnDuplicate.FlatAppearance.MouseOverBackColor = Theme.Hover(Theme.DarkGold);
            Theme.SetIcon(btnDuplicate, Theme.Glyph.Add, 14);
            new ToolTip().SetToolTip(btnDuplicate, "Aur suit add karein");
            Theme.RoundCorners(btnDuplicate, Px(15));
            btnDuplicate.Click += (_, _) => {
                var copy = AddFieldRowCore(panel, def, "", Array.Empty<string>(),
                    scrollIntoView: true, onChanged: onChanged, accent: accent);
                panel.Controls.SetChildIndex(copy, panel.Controls.GetChildIndex(row) + 1);
                RepositionPosSpecialRowsCore(panel);
                onChanged?.Invoke();
            };
            row.Controls.Add(btnDuplicate);
            cursorX += btnDuplicate.Width + 12;
        }

        // Center every control in the painted band by its real height, so at any Windows
        // scaling (100%…200%) the value boxes, chips and buttons line up and nothing clips.
        foreach (Control c in row.Controls) c.Top = RowFieldTop + (RowFieldHeight - c.Height) / 2;

        Theme.PaintFieldBand(row, RowFieldTop, RowFieldHeight, bordered.ToArray());

        void FitWidth() => row.Width = Math.Max(Math.Max(panel.ClientSize.Width - 4, 480), cursorX + 8);
        FitWidth();
        panel.Resize += (_, _) => FitWidth();
        panel.Controls.Add(row);
        if (scrollIntoView) panel.ScrollControlIntoView(row);
        return row;
    }

    // ── Point Of Sale ────────────────────────────────────────────────────────

    public const string TotalRowTag = "TotalRow";
    public const string CustomerPayRowTag = "CustomerPayRow";
    public const string BaaqayaRowTag = "BaaqayaRow";
    public const string AdvanceFieldName = "ایڈوانس";
    public const string DiscountFieldName = "ڈسکاؤنٹ";
    public const string CustomerPayFieldName = "ادا شدہ رقم";
    public const string RemainingFieldName = "سابقہ رقم";
    public const string SuitStitchingFieldName = "سوٹ سلائی";
    public const string MeasurementNoteFieldName = "نوٹ"; // free-text note, last field of Shalwar Kameez
    public const string SuitPurchaseFieldName = "سوٹ خریداری";
    public const string StockComboTag = "stock";
    public const string StockNonePlaceholder = "-- No stock item --";
    public const string StockOtherOption = "Other...";
    private static readonly Font ValueFont = new("Segoe UI", 12f);
    private const int UrduInkCentre = 13;
    private const int LatinInkCentre = 11;
    private int BandCentre => RowFieldTop + (RowFieldHeight - 1) / 2;
    private int RowFieldHeight => Px(42); // painted field band, scaled to DPI
    private int RowFieldTop => Px(10);

    private static Panel BuildComputedRow(FlowLayoutPanel panel, string label, object rowTag, Color accent) {
        var row = new Panel { Height = panel.LogicalToDeviceUnits(58), Margin = new Padding(0, 6, 0, 0), BackColor = accent, Tag = rowTag };

        int cursorX = 12;

        var lblName = new TextBox {
            Text = label,
            Tag = "field",
            ReadOnly = true,
            TabStop = false,
            Location = new Point(cursorX, 10),
            Width = panel.LogicalToDeviceUnits(190),
            Font = Theme.UrduFont,
            ForeColor = Theme.TextOnDark,
            RightToLeft = RightToLeft.Yes,
            TextAlign = HorizontalAlignment.Right,
            BorderStyle = BorderStyle.None,
            BackColor = accent,
            AutoSize = false,
            Height = panel.LogicalToDeviceUnits(38)
        };
        Theme.CenterUrduInk(lblName);
        row.Controls.Add(lblName);
        cursorX += lblName.Width + 12;

        var txtValue = new TextBox {
            Text = "0",
            Tag = "value",
            ReadOnly = true,
            TabStop = false,
            Location = new Point(cursorX, 10),
            Width = panel.LogicalToDeviceUnits(140),
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.NormalGrey,
            ForeColor = Theme.TextOnNormal,
            TextAlign = HorizontalAlignment.Center
        };
        row.Controls.Add(txtValue);
        cursorX += txtValue.Width + 8;

        var lblRs = new Label {
            Text = "Rs",
            Location = new Point(cursorX, 16),
            AutoSize = true,
            ForeColor = Theme.TextOnDark,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold)
        };
        row.Controls.Add(lblRs);

        // Center label, value box and "Rs" on the row by their real heights (any DPI).
        foreach (Control c in row.Controls) c.Top = (row.Height - c.Height) / 2;
        Theme.PaintFieldBorders(row, txtValue);

        void FitWidth() => row.Width = Math.Max(panel.ClientSize.Width, 480);
        FitWidth();
        panel.Resize += (_, _) => FitWidth();

        return row;
    }

    private Panel BuildTotalRow(string section) =>
        BuildComputedRow(_sectionPanels[section], "ٹوٹل بل", TotalRowTag, Theme.DarkGrey);

    private Panel BuildBaaqayaRow(string section) =>
        BuildComputedRow(_sectionPanels[section], "باقی", BaaqayaRowTag, Theme.DarkGrey);

    private void RepositionPosSpecialRows(string section) => RepositionPosSpecialRowsCore(_sectionPanels[section]);

    private void RepositionPosSpecialRowsCore(FlowLayoutPanel panel) {
        Control? total = null, customerPay = null, baaqaya = null;
        foreach (Control c in panel.Controls) {
            if (Equals(c.Tag, TotalRowTag)) total = c;
            else if (Equals(c.Tag, CustomerPayRowTag)) customerPay = c;
            else if (Equals(c.Tag, BaaqayaRowTag)) baaqaya = c;
        }
        var last = panel.Controls.Count - 1;
        if (total != null) panel.Controls.SetChildIndex(total, last);
        if (customerPay != null) panel.Controls.SetChildIndex(customerPay, last);
        if (baaqaya != null) panel.Controls.SetChildIndex(baaqaya, last);
    }

    private void RecalculatePos(string section) => RecalculatePosCore(_sectionPanels[section]);

    private void RecalculatePosCore(FlowLayoutPanel panel) {
        TextBox? totalBox = null, baaqayaBox = null, customerPayBox = null;
        decimal total = 0;

        foreach (Control c in panel.Controls) {
            if (c is not Panel rowPanel) continue;
            TextBox? tField = null, tVal = null, tQty = null;
            foreach (Control cc in rowPanel.Controls) {
                if (cc is not TextBox tb) continue;
                switch (tb.Tag as string) {
                    case "field": tField = tb; break;
                    case "value": tVal = tb; break;
                    case "qty": tQty = tb; break;
                }
            }

            if (Equals(rowPanel.Tag, TotalRowTag)) { totalBox = tVal; continue; }
            if (Equals(rowPanel.Tag, BaaqayaRowTag)) { baaqayaBox = tVal; continue; }
            if (Equals(rowPanel.Tag, CustomerPayRowTag)) { customerPayBox = tVal; continue; }

            decimal.TryParse(tVal?.Text.Trim(), out var amount);
            if (tQty != null) {
                decimal.TryParse(tQty.Text.Trim(), out var qty);
                amount *= qty == 0 && string.IsNullOrEmpty(tQty.Text.Trim()) ? 1 : qty;
            }
            var fieldName = tField?.Text.Trim();
            total += fieldName == AdvanceFieldName || fieldName == DiscountFieldName ? -amount : amount;
        }

        if (totalBox != null) totalBox.Text = total.ToString("N0");

        decimal.TryParse(customerPayBox?.Text.Trim(), out var paid);
        if (baaqayaBox != null) baaqayaBox.Text = (total - paid).ToString("N0");
    }

    private void BuildPosFields(FlowLayoutPanel panel, string section, List<Measurement> existing, Action onChanged, Color accent) {
        _stockRowsBuilt = 0;
        if (existing.Count > 0) {
            var defsByName = Database.DefaultFields.TryGetValue(section, out var defs)
                ? defs.ToDictionary(d => d.Name)
                : new Dictionary<string, FieldDef>();
            foreach (var m in existing) {
                if (m.FieldName == CustomerPayFieldName) continue;
                var def = defsByName.TryGetValue(m.FieldName, out var d) ? d : new FieldDef { Name = m.FieldName };
                var selected = m.SelectedOptions?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();
                AddFieldRowCore(panel, def, m.Value ?? "", selected, scrollIntoView: false, onChanged: onChanged, quantity: m.Quantity, accent: accent);
            }

            if (defsByName.TryGetValue(DiscountFieldName, out var discountDef)
                && !existing.Any(m => m.FieldName == DiscountFieldName)) {
                AddFieldRowCore(panel, discountDef, "", Array.Empty<string>(),
                    scrollIntoView: false, onChanged: onChanged, accent: accent);
            }
        }
        else {
            foreach (var f in Database.DefaultFields[section])
                AddFieldRowCore(panel, f, "", Array.Empty<string>(), scrollIntoView: false, onChanged: onChanged, accent: accent);
        }

        panel.Controls.Add(BuildComputedRow(panel, "ٹوٹل بل", TotalRowTag, accent));

        var customerPayValue = existing.FirstOrDefault(m => m.FieldName == CustomerPayFieldName)?.Value ?? "";
        var customerPayDef = new FieldDef { Name = CustomerPayFieldName, ValuePlaceholder = "Amount...", UnitLabel = "Rs", Numeric = true };
        AddFieldRowCore(panel, customerPayDef, customerPayValue, Array.Empty<string>(),
            scrollIntoView: false, onChanged: onChanged, removable: false, rowTag: CustomerPayRowTag);

        panel.Controls.Add(BuildComputedRow(panel, "باقی", BaaqayaRowTag, accent));
        RecalculatePosCore(panel);
    }

    private void SaveHistoryBar(Order pastOrder, FlowLayoutPanel barPanel, string section) {
        var updated = new List<Measurement>();
        foreach (Control row in barPanel.Controls) {
            if (row is not Panel rowPanel) continue;
            if (Equals(rowPanel.Tag, TotalRowTag) || Equals(rowPanel.Tag, BaaqayaRowTag)) continue;
            TextBox? tField = null, tVal = null, tQty = null;
            var checkedOptions = new List<string>();
            foreach (Control c in rowPanel.Controls) {
                if (c is TextBox tb) {
                    switch (tb.Tag as string) {
                        case "field": tField = tb; break;
                        case "value": tVal = tb; break;
                        case "qty": tQty = tb; break;
                    }
                }
                else if (c is CheckBox { Checked: true } cb) checkedOptions.Add(cb.Text);
            }

            var fn = tField?.Text.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(fn)) continue;
            updated.Add(new Measurement {
                Section = section,
                FieldName = fn,
                Value = tVal?.Text.Trim().NullIfEmpty(),
                SelectedOptions = checkedOptions.Count > 0 ? string.Join(",", checkedOptions) : null,
                Quantity = tQty?.Text.Trim().NullIfEmpty()
            });
        }

        pastOrder.Measurements = pastOrder.Measurements.Where(m => m.Section != section).Concat(updated).ToList();
        Database.SaveOrder(pastOrder);
    }

    public static decimal ComputePosTotal(List<Measurement> posMeasurements) {
        decimal total = 0;
        foreach (var m in posMeasurements) {
            if (m.FieldName == CustomerPayFieldName) continue;
            decimal.TryParse(m.Value, out var amount);
            if (!string.IsNullOrEmpty(m.Quantity)) {
                decimal.TryParse(m.Quantity, out var qty);
                amount *= qty;
            }
            total += m.FieldName == AdvanceFieldName || m.FieldName == DiscountFieldName ? -amount : amount;
        }
        return total;
    }

    // Suits to stitch on a slip, across every "suit stitching" row (the "+" button can add
    // several). A row with an amount but a blank quantity still counts as one suit.
    public static int CountStitchingSuits(IEnumerable<Measurement> posMeasurements) =>
        posMeasurements
            .Where(m => m.FieldName == SuitStitchingFieldName)
            .Sum(m => int.TryParse(m.Quantity, out var qty) ? qty
                    : string.IsNullOrWhiteSpace(m.Value) ? 0 : 1);

    public static decimal ComputePosPaid(List<Measurement> posMeasurements) {
        decimal.TryParse(posMeasurements.FirstOrDefault(m => m.FieldName == CustomerPayFieldName)?.Value, out var paid);
        return paid;
    }

    public static decimal ComputePosBaaqaya(List<Measurement> posMeasurements) =>
        ComputePosTotal(posMeasurements) - ComputePosPaid(posMeasurements);

    // 96-DPI logical pixels → this monitor's pixels. Controls built in code after
    // InitializeComponent are not auto-scaled, so their sizes go through this.
    private int Px(int logical) => LogicalToDeviceUnits(logical);

    // Toolbar buttons grow to fit text + icon; the given size (at 100% scaling) is a floor.
    private void FitToolbarButton(Button btn, int minWidth, int minHeight) {
        btn.MinimumSize = new Size(Px(minWidth), Px(minHeight));
        btn.AutoSize = true;
        btn.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        btn.Padding = new Padding(Px(6), 0, Px(6), 0);
        btn.Margin = new Padding(Px(4), 0, Px(4), 0);
    }

    private (Panel Outer, Panel Body, FlowLayoutPanel Inner, Action Relayout) BuildCollapsibleBar(
        FlowLayoutPanel outerScroll, string label, bool startExpanded, Color? headerColor = null) {
        var outer = new Panel { Height = Px(36), Margin = new Padding(0, 0, 0, 6), BackColor = Theme.NormalGrey };

        var header = new Panel { Dock = DockStyle.Top, Height = Px(36), BackColor = headerColor ?? Theme.DarkGrey, Cursor = Cursors.Hand };
        var lblChevron = new Label {
            Text = startExpanded ? "▾" : "▸",
            ForeColor = Theme.TextOnDark,
            AutoSize = true,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold)
        };
        var lblLabel = new Label {
            Text = label,
            ForeColor = Theme.TextOnDark,
            AutoSize = true,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold)
        };
        header.Controls.Add(lblChevron);
        header.Controls.Add(lblLabel);

        // Label goes right after the chevron's real (DPI-scaled) width — at a fixed x it
        // overlapped the chevron at 150% scaling and hid the first digit of the date.
        lblChevron.Location = new Point(Px(12), (header.Height - lblChevron.Height) / 2);
        lblLabel.Location = new Point(lblChevron.Right + Px(4), (header.Height - lblLabel.Height) / 2);

        var body = new Panel { Location = new Point(0, header.Height), BackColor = Theme.NormalGrey, Visible = startExpanded };

        var inner = new FlowLayoutPanel {
            Location = new Point(0, 0),
            Width = Math.Max(outerScroll.ClientSize.Width, 480),
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = false,
            BackColor = Theme.NormalGrey,
            Padding = new Padding(0, 6, 0, 6)
        };
        body.Controls.Add(inner);

        void Relayout() {
            inner.PerformLayout();
            int innerBottom = 0;
            foreach (Control c in inner.Controls) innerBottom = Math.Max(innerBottom, c.Bottom);
            inner.Height = innerBottom + inner.Padding.Bottom;

            int bodyBottom = 0;
            foreach (Control c in body.Controls) bodyBottom = Math.Max(bodyBottom, c.Bottom);
            body.Height = bodyBottom + 8;
            body.Width = inner.Width;

            if (body.Visible) {
                outerScroll.SuspendLayout();
                outer.Height = header.Height + body.Height;
                outerScroll.ResumeLayout(true);
                outerScroll.PerformLayout();
            }
        }

        outer.Controls.Add(body);
        outer.Controls.Add(header);
        outer.Height = header.Height + (startExpanded ? body.Height : 0);

        header.Click += (_, _) => {
            outerScroll.SuspendLayout();
            body.Visible = !body.Visible;
            lblChevron.Text = body.Visible ? "▾" : "▸";
            outer.Height = header.Height + (body.Visible ? body.Height : 0);
            outerScroll.ResumeLayout(true);
            outerScroll.PerformLayout();
        };

        void FitWidth() {
            outer.Width = Math.Max(outerScroll.ClientSize.Width, 480);
            inner.Width = outer.Width;
            Relayout();
        }
        FitWidth();
        outerScroll.Resize += (_, _) => FitWidth();

        return (outer, body, inner, Relayout);
    }

    private Panel BuildHistoryBar(string section, Order pastOrder, List<Measurement> pastPos) {
        var panel = _sectionPanels[section];
        var dateText = DateTime.TryParse(pastOrder.CreatedAt, out var dt) ? dt.ToString("dd MMM yyyy") : "";
        var (outer, body, barScroll, relayout) = BuildCollapsibleBar(panel, dateText, startExpanded: false, headerColor: Theme.RowAlt);

        var barToolbar = new FlowLayoutPanel {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            BackColor = Theme.RowAlt,
            Padding = new Padding(Px(6), Px(5), Px(6), Px(5))
        };
        var btnAddField = new Button {
            Text = "Add Field",
            BackColor = Theme.NormalGrey,
            ForeColor = Theme.TextOnNormal,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        FitToolbarButton(btnAddField, 120, 28);
        btnAddField.FlatAppearance.BorderSize = 0;
        Theme.ApplyLightHover(btnAddField);
        Theme.SetIcon(btnAddField, Theme.Glyph.Add);
        Theme.RoundCorners(btnAddField, 6);

        var btnUpdate = new Button {
            Text = "Update Slip",
            BackColor = Theme.NormalGrey,
            ForeColor = Theme.TextOnNormal,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        FitToolbarButton(btnUpdate, 120, 28);
        btnUpdate.FlatAppearance.BorderSize = 0;
        Theme.ApplyLightHover(btnUpdate);
        Theme.SetIcon(btnUpdate, Theme.Glyph.Save);
        Theme.RoundCorners(btnUpdate, 6);

        barToolbar.Controls.Add(btnAddField);
        barToolbar.Controls.Add(btnUpdate);
        body.Controls.Add(barToolbar);

        void PositionToolbar() {
            barToolbar.Location = new Point(0, barScroll.Bottom + 4);
            barToolbar.MinimumSize = new Size(barScroll.Width, 0); // full-width strip; height follows the buttons
        }

        void OnBarChanged() {
            RecalculatePosCore(barScroll);
            PositionToolbar();
            relayout();
        }

        BuildPosFields(barScroll, section, pastPos, OnBarChanged, Theme.RowAlt);
        PositionToolbar();
        relayout();
        panel.Resize += (_, _) => PositionToolbar();

        btnAddField.Click += (_, _) => {
            var newDef = new FieldDef { Name = "", ValuePlaceholder = "Amount...", UnitLabel = "Rs", Numeric = true };
            AddFieldRowCore(barScroll, newDef, "", Array.Empty<string>(), onChanged: OnBarChanged, accent: Theme.RowAlt);
            RepositionPosSpecialRowsCore(barScroll);
            OnBarChanged();
        };
        btnUpdate.Click += (_, _) => {
            SaveHistoryBar(pastOrder, barScroll, section);
            MessageBox.Show("Purani slip update ho gayi.", "National Tailor",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        return outer;
    }

    private void StartNewSlip() {
        // A new slip replaces the current one on screen, so nothing typed may be lost:
        // a never-saved slip must be saved first, and unsaved edits need a confirmation.
        if (_order.Id == 0) {
            MessageBox.Show("Pehle 'Save Customer' dabayein taake yeh slip save ho jaye, phir New Slip banayein.",
                "National Tailor", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (PosSlipHasUnsavedChanges() &&
            MessageBox.Show("Is slip mein kuch changes abhi save nahi hui. New Slip banane se woh chali jayengi.\n\nPhir bhi New Slip banayein?",
                "National Tailor", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;

        var previousBaaqaya = ComputePosBaaqaya(_order.ForSection("Point Of Sale"));
        var newOrder = new Order { CustomerId = _customer.Id, Status = OrderStatus.Pending };

        foreach (var m in _order.Measurements.Where(m => m.Section != "Point Of Sale"))
            newOrder.Measurements.Add(new Measurement {
                Section = m.Section,
                FieldName = m.FieldName,
                Value = m.Value,
                SelectedOptions = m.SelectedOptions,
                Quantity = m.Quantity
            });

        foreach (var f in Database.DefaultFields["Point Of Sale"])
            newOrder.Measurements.Add(new Measurement {
                Section = "Point Of Sale",
                FieldName = f.Name,
                Value = f.Name == RemainingFieldName ? previousBaaqaya.ToString() : null
            });

        _order = newOrder;
        RebuildTab("Point Of Sale");
    }

    // True when the Point Of Sale rows on screen differ from the saved slip. Rows are
    // compared as (field, amount, qty) sets; empty rows are ignored on both sides, since
    // opening an old slip adds an empty Discount row that was never saved.
    private bool PosSlipHasUnsavedChanges() {
        if (!_sectionPanels.TryGetValue("Point Of Sale", out var panel)) return false;

        static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        var onScreen = new List<string>();
        foreach (Control row in panel.Controls) {
            if (row is not Panel rowPanel) continue;
            if (Equals(rowPanel.Tag, TotalRowTag) || Equals(rowPanel.Tag, BaaqayaRowTag)) continue; // computed
            TextBox? tField = null, tVal = null, tQty = null;
            foreach (Control c in rowPanel.Controls) {
                if (c is not TextBox tb) continue;
                switch (tb.Tag as string) {
                    case "field": tField = tb; break;
                    case "value": tVal = tb; break;
                    case "qty": tQty = tb; break;
                }
            }
            var (field, value, qty) = (Clean(tField?.Text), Clean(tVal?.Text), Clean(tQty?.Text));
            if (field == null || (value == null && qty == null)) continue;
            onScreen.Add($"{field}|{value}|{qty}");
        }

        var saved = _order.ForSection("Point Of Sale")
            .Select(m => (field: Clean(m.FieldName), value: Clean(m.Value), qty: Clean(m.Quantity)))
            .Where(m => m.field != null && (m.value != null || m.qty != null))
            .Select(m => $"{m.field}|{m.value}|{m.qty}")
            .ToList();

        onScreen.Sort(StringComparer.Ordinal);
        saved.Sort(StringComparer.Ordinal);
        return !onScreen.SequenceEqual(saved);
    }

    private void RebuildTab(string section) {
        int index = -1;
        for (int i = 0; i < tabControl.TabPages.Count; i++)
            if (tabControl.TabPages[i].Text == section) { index = i; break; }
        if (index < 0) return;

        var oldTab = tabControl.TabPages[index];
        var newTab = BuildMeasurementTab(section);
        tabControl.TabPages.RemoveAt(index);
        oldTab.Dispose();
        tabControl.TabPages.Insert(index, newTab);
        tabControl.SelectedIndex = index;
    }

    // ── Print ─────────────────────────────────────────────────────────────────

    private void PrintSection(string section) {
        // Collect current field values from the UI (not just saved DB values)
        _printSection = section;
        _printRows = CollectRows(section);

        if (_printRows.Count == 0) {
            MessageBox.Show("Print karne ke liye koi measurement nahi hai.",
                "National Tailor", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var printDoc = new PrintDocument();
        printDoc.DocumentName = $"National Tailor - {PrintName} - {section}";
        printDoc.PrintPage += PrintPage;
        var paper = LoadPaperChoice();
        ApplyPaper(printDoc, paper);

        using var preview = new PrintPreviewDialog {
            Document = printDoc,
            WindowState = FormWindowState.Maximized,
            Text = $"Print Preview — {PrintName} — {section}"
        };
        preview.PrintPreviewControl.AutoZoom = false;
        preview.PrintPreviewControl.Zoom = 2.0;
        SelectPreviewZoom(preview, "200%");
        AddPaperPicker(preview, printDoc, paper);
        preview.ShowDialog(this);
    }

    // Paper choices in the print preview. Sizes are in hundredths of an inch; roll paper
    // gets a long page (39") so a whole slip prints on one sheet, A5/A4 keep their real size.
    private record PaperChoice(string Name, int Width, int Height, PaperKind Kind = PaperKind.Custom);

    private static readonly PaperChoice[] PaperChoices = {
        new("58mm Roll",            228, 3900),
        // In-between widths: many 80mm printers only print ~72mm of the roll, and a slip
        // laid out for the full 80mm gets cut off on the right.
        new("70mm Roll",            276, 3900),
        new("72mm Roll",            283, 3900),
        new("74mm Roll",            291, 3900),
        new("76mm Roll",            299, 3900),
        new("78mm Roll",            307, 3900),
        new("80mm Roll (3 inch)",   315, 3900),
        new("104mm Roll (4 inch)",  409, 3900),
        new("A5",                   583,  827, PaperKind.A5),
        new("A4",                   827, 1169, PaperKind.A4),
    };

    private const string DefaultPaperName = "80mm Roll (3 inch)";

    // The last paper picked is remembered per computer, next to the database.
    private static string PaperChoiceFile => Path.Combine(AppPaths.DataFolder, "print-paper.txt");

    private static PaperChoice LoadPaperChoice() {
        try {
            var saved = File.Exists(PaperChoiceFile) ? File.ReadAllText(PaperChoiceFile).Trim() : "";
            return PaperChoices.FirstOrDefault(p => p.Name == saved)
                ?? PaperChoices.First(p => p.Name == DefaultPaperName);
        }
        catch {
            return PaperChoices.First(p => p.Name == DefaultPaperName);
        }
    }

    private static void SavePaperChoice(PaperChoice choice) {
        try { File.WriteAllText(PaperChoiceFile, choice.Name); }
        catch { }
    }

    private static void ApplyPaper(PrintDocument doc, PaperChoice choice) {
        try {
            // Prefer the printer's own matching size, otherwise define it ourselves. A4/A5 match
            // by kind. Rolls match by width ±1mm (the list has 2mm steps, so a wider tolerance
            // would grab a neighbouring size) AND a long page (≥ 11"): matching on width alone
            // picked "Business Card 55x85mm" for 58mm and cut the slip after 3.3".
            var sizes = doc.PrinterSettings.PaperSizes.Cast<PaperSize>().ToList();
            var existing = choice.Kind != PaperKind.Custom
                ? sizes.FirstOrDefault(p => p.Kind == choice.Kind)
                : sizes.FirstOrDefault(p => Math.Abs(p.Width - choice.Width) <= 4 && p.Height >= 1100);

            doc.DefaultPageSettings.PaperSize = existing
                ?? new PaperSize(choice.Name, choice.Width, choice.Height);

            doc.DefaultPageSettings.Margins = new Margins(12, 12, 12, 12);
            doc.OriginAtMargins = false;
        }
        catch {
        }
    }

    // Adds a "Paper:" dropdown to the preview's toolbar; changing it re-lays out the slip.
    private static void AddPaperPicker(PrintPreviewDialog preview, PrintDocument doc, PaperChoice current) {
        try {
            var strip = preview.Controls.OfType<ToolStrip>().FirstOrDefault();
            if (strip == null) return;

            var combo = new ToolStripComboBox {
                DropDownStyle = ComboBoxStyle.DropDownList,
                AutoSize = false,
                Width = preview.LogicalToDeviceUnits(170),
                ToolTipText = "Printer ke paper ka size"
            };
            combo.Items.AddRange(PaperChoices.Select(p => (object)p.Name).ToArray());
            combo.SelectedItem = current.Name;
            combo.SelectedIndexChanged += (_, _) => {
                var choice = PaperChoices.FirstOrDefault(p => p.Name == combo.SelectedItem as string);
                if (choice == null) return;
                ApplyPaper(doc, choice);
                SavePaperChoice(choice);
                preview.PrintPreviewControl.InvalidatePreview();
            };

            strip.Items.Add(new ToolStripSeparator());
            strip.Items.Add(new ToolStripLabel("Paper:"));
            strip.Items.Add(combo);
        }
        catch {
        }
    }

    private static void SelectPreviewZoom(PrintPreviewDialog preview, string label) {
        try {
            var strip = preview.Controls.OfType<ToolStrip>().FirstOrDefault();
            var split = strip?.Items.OfType<ToolStripSplitButton>().FirstOrDefault();
            if (split == null) return;

            foreach (var item in split.DropDownItems.OfType<ToolStripMenuItem>())
                item.Checked = item.Text == label;
        }
        catch {
        }
    }

    // The suit chosen in a suit-purchase row's dropdown, as it should read on the receipt:
    // "Cotton - Black" for a stock item (without the "(50 left)" count), the typed text for
    // "Other...", or null when nothing was picked.
    private static string? PickedSuitName(ComboBox? combo) {
        if (combo == null) return null;
        if (combo.SelectedItem is StockItem item)
            return string.IsNullOrWhiteSpace(item.Color) ? item.SuitType : $"{item.SuitType} - {item.Color}";
        if (combo.DropDownStyle == ComboBoxStyle.DropDown) {
            var typed = TypedComboText(combo);
            if (typed.Length > 0 && typed != StockOtherOption) return typed;
        }
        return null;
    }

    // What is really typed in an editable combo. While "Other..." is still the selected item,
    // WinForms' ComboBox.Text returns that item ("Other...") instead of the typed name, so
    // read the edit box's own text from Windows.
    private static string TypedComboText(ComboBox combo) {
        if (!combo.IsHandleCreated) return combo.Text.Trim();
        var text = new System.Text.StringBuilder(GetWindowTextLength(combo.Handle) + 1);
        GetWindowText(combo.Handle, text, text.Capacity);
        return text.ToString().Trim();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder text, int maxCount);

    // Customer details as typed on the Customer Info tab right now. _customer is only
    // updated on Save, so a slip printed before saving showed no phone number.
    private string PrintName => txtName.Text.Trim();
    private string? PrintPhone => txtPhone.Text.Trim().NullIfEmpty();
    private string? PrintSerial => txtSerial.Text.Trim().NullIfEmpty();

    private List<(string, string)> CollectRows(string section) {
        var list = new List<(string, string)>();
        if (!_sectionPanels.TryGetValue(section, out var panel)) return list;

        foreach (Control row in panel.Controls) {
            if (row is not Panel rowPanel) continue;
            TextBox? tField = null, tVal = null, tQty = null;
            ComboBox? stockCombo = null;
            var checkedOptions = new List<string>();
            foreach (Control c in rowPanel.Controls) {
                if (c is TextBox tb) {
                    switch (tb.Tag as string) {
                        case "field": tField = tb; break;
                        case "value": tVal = tb; break;
                        case "qty": tQty = tb; break;
                    }
                }
                else if (c is ComboBox { Tag: StockComboTag } combo) stockCombo = combo;
                else if (c is CheckBox { Checked: true } cb) checkedOptions.Add(cb.Text);
            }

            // A "suit purchase" row prints the suit that was picked (stock item or a name typed
            // via "Other...") instead of the generic field name.
            var fn = PickedSuitName(stockCombo) ?? tField?.Text.Trim() ?? "";
            var valParts = new List<string>();
            var v = tVal?.Text.Trim();
            if (!string.IsNullOrEmpty(v))
                valParts.Add(!string.IsNullOrEmpty(tQty?.Text.Trim()) ? $"{tQty.Text.Trim()} x {v}" : v);
            if (checkedOptions.Count > 0) valParts.Add(string.Join(" / ", checkedOptions));
            if (valParts.Count == 0) continue; // empty fields are skipped on the printed receipt
            list.Add((fn, string.Join("   ", valParts)));
        }
        return list;
    }

    private void PrintPage(object sender, PrintPageEventArgs e) {
        var g = e.Graphics!;

        float x = e.MarginBounds.Left;
        float pageW = e.MarginBounds.Width;
        float y = e.MarginBounds.Top;

        using var shopFont = new Font("Segoe UI", 13f, FontStyle.Bold);
        using var subFont = new Font("Segoe UI", 7f, FontStyle.Italic);
        using var darkBrush = new SolidBrush(Color.Black);
        using var grayBrush = new SolidBrush(Color.FromArgb(120, 0, 0, 0));

        using var centerFormat = new StringFormat { Alignment = StringAlignment.Center };
        using var labelFormat = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
        using var valueFormat = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };

        var logo = ShopLogo;
        if (logo != null) {
            const float logoHeight = 34f;
            var logoWidth = Math.Min(pageW, logo.Width * logoHeight / logo.Height);
            g.DrawImage(logo, x + (pageW - logoWidth) / 2f, y, logoWidth, logoHeight);
            y += logoHeight + 6;
        }
        else {
            g.DrawString("National Tailor", shopFont, darkBrush, new RectangleF(x, y, pageW, 22f), centerFormat);
            y += shopFont.GetHeight(g) + 1;
            g.DrawString("Professional Tailoring Services", subFont, darkBrush, new RectangleF(x, y, pageW, 14f), centerFormat);
            y += subFont.GetHeight(g) + 6;
        }

        using var rulePen = new Pen(Color.Black, 1f);
        g.DrawLine(rulePen, x, y, x + pageW, y);
        y += 4;

        // Shop contact block between two rules; each line wraps to the paper width, so the
        // long address still fits a 58mm roll.
        using (var contactFont = new Font("Segoe UI", 7.5f)) {
            foreach (var full in ShopContactLines) {
                // A line too wide for the roll splits after "/" (between the two phone
                // numbers) rather than letting GDI+ break inside a number at its hyphen.
                var slash = full.IndexOf('/');
                var parts = g.MeasureString(full, contactFont).Width > pageW && slash > 0
                    ? new[] { full[..(slash + 1)], full[(slash + 1)..] }
                    : new[] { full };
                foreach (var line in parts) {
                    var h = g.MeasureString(line, contactFont, (int)pageW, centerFormat).Height;
                    g.DrawString(line, contactFont, darkBrush, new RectangleF(x, y, pageW, h + 1), centerFormat);
                    y += h;
                }
            }
        }
        y += 4;
        g.DrawLine(rulePen, x, y, x + pageW, y);
        y += 6;

        // Customer details bold and solid black (grey labels smudge on thermal paper).
        using var infoFont = new Font("Segoe UI", 8f, FontStyle.Bold);
        if (PrintSerial != null)
            DrawInfoRow(g, infoFont, darkBrush, darkBrush, x, pageW, ref y, "Serial", PrintSerial);
        DrawInfoRow(g, infoFont, darkBrush, darkBrush, x, pageW, ref y, "Name", PrintName, valueScale: 1.35f);
        DrawInfoRow(g, infoFont, darkBrush, darkBrush, x, pageW, ref y, "Phone", PrintPhone ?? "-");
        DrawInfoRow(g, infoFont, darkBrush, darkBrush, x, pageW, ref y, "Date", DateTime.Now.ToString("dd-MM-yyyy"));

        y += 4;
        g.DrawLine(rulePen, x, y, x + pageW, y);
        y += 6;

        bool isPosSlip = _printSection == "Point Of Sale";
        // "Point Of Sale" is the tab's internal name; the customer's slip says Cash Receipt.
        var slipTitle = isPosSlip ? "Cash Receipt" : $"{_printSection} Measurements";
        // Shrink the title until it fits — on 58mm "Shalwar Kameez Measurements" lost its last "s".
        var secSize = 9.5f;
        while (secSize > 6.5f) {
            using var probe = new Font("Segoe UI", secSize, FontStyle.Bold);
            if (g.MeasureString(slipTitle, probe).Width <= pageW) break;
            secSize -= 0.5f;
        }
        using var secFont = new Font("Segoe UI", secSize, FontStyle.Bold);
        g.DrawString(slipTitle, secFont, darkBrush, new RectangleF(x, y, pageW, secFont.GetHeight(g) + 2), centerFormat);
        y += secFont.GetHeight(g) + 5;

        using var dottedPen = new Pen(Color.FromArgb(150, 0, 0, 0), 1f) {
            DashStyle = System.Drawing.Drawing2D.DashStyle.Dot
        };
        using var latinFont = new Font("Segoe UI", 8.5f);

        Font FontFor(string text) =>
            text.Any(ch => ch >= 0x0600 && ch <= 0x06FF) ? Theme.UrduFontSmall : latinFont;

        const float rowH = 22f;
        const float fractionRowH = 30f;
        // Measurement slips: name | value. Cash Receipt: Product | Qty | Amount, where
        // "2 x 1000" goes under Qty and its total (2,000) under Amount.
        using var headFont = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        float valueW = isPosSlip ? pageW * 0.24f : pageW * 0.38f;
        float qtyW = isPosSlip ? pageW * 0.30f : 0f;
        if (isPosSlip) {
            // On 58mm the "Amount" heading would be cut to "Amo..."; widen that column
            // just enough, taking the space from Qty (which has room to spare).
            var needed = g.MeasureString("Amount", headFont).Width + 2f;
            if (needed > valueW) { qtyW -= needed - valueW; valueW = needed; }
        }
        float labelW = pageW - qtyW - valueW;
        float qtyX = x + labelW, valueX = qtyX + qtyW;
        using var qtyFormat = new StringFormat {
            Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter
        };

        // Column headings over the receipt's line items.
        if (isPosSlip) {
            const float headH = 16f;
            g.DrawString("Product", headFont, darkBrush, new RectangleF(x, y, labelW, headH), labelFormat);
            g.DrawString("Qty", headFont, darkBrush, new RectangleF(qtyX, y, qtyW, headH), qtyFormat);
            g.DrawString("Amount", headFont, darkBrush, new RectangleF(valueX, y, valueW, headH), valueFormat);
            y += headH;
            g.DrawLine(rulePen, x, y, x + pageW, y);
            y += 2;
        }

        // On the receipt the product names use the note's style (bold, 11pt Urdu) so they
        // stay readable on thermal paper; each row grows to fit the taller Nastaliq line.
        using var productUrduFont = new Font("Urdu Typesetting", 11f, FontStyle.Bold);
        using var productLatinFont = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        // Measurement slips (Shirt, Shalwar Kameez): field names and the measurements
        // themselves bold and one size up, so the tailor can read them off thermal paper.
        using var measureUrduFont = new Font("Urdu Typesetting", 12f, FontStyle.Bold);
        using var measureLatinFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        static bool IsUrdu(string text) => text.Any(ch => ch >= 0x0600 && ch <= 0x06FF);
        Font LabelFontFor(string text) =>
            isPosSlip ? (IsUrdu(text) ? productUrduFont : productLatinFont)
                      : (IsUrdu(text) ? measureUrduFont : measureLatinFont);
        Font ValueFontFor(string text) =>
            isPosSlip ? FontFor(text) : (IsUrdu(text) ? measureUrduFont : measureLatinFont);

        foreach (var (field, val) in _printRows) {
            // The free-text note can be long: its name on one line, the text wrapped over the
            // full paper width below it (the narrow value column would cut it with "...").
            if (!isPosSlip && field == MeasurementNoteFieldName) {
                var noteLabelFont = LabelFontFor(field);
                var noteFont = ValueFontFor(val);
                var nameH = g.MeasureString(field, noteLabelFont).Height;
                g.DrawString(field, noteLabelFont, darkBrush, new RectangleF(x, y, pageW, nameH), labelFormat);
                y += nameH;

                using var noteFormat = new StringFormat(IsUrdu(val) ? StringFormatFlags.DirectionRightToLeft : default) {
                    Alignment = StringAlignment.Near
                };
                var noteH = g.MeasureString(val, noteFont, (int)pageW, noteFormat).Height;
                g.DrawString(val, noteFont, darkBrush, new RectangleF(x, y, pageW, noteH + 1), noteFormat);
                y += noteH + 2;
                g.DrawLine(dottedPen, x, y, x + pageW, y);
                y += 2;
                continue;
            }

            var thisRowH = FractionPattern.IsMatch(val.Trim()) ? fractionRowH : rowH;
            var labelFont = LabelFontFor(field);
            var valueFont = ValueFontFor(val);
            // Rows grow to fit the bigger fonts (Nastaliq lines are tall) and a long product
            // name that wraps onto a second line in the narrower receipt column.
            thisRowH = Math.Max(thisRowH, g.MeasureString(field, labelFont, (int)labelW).Height);
            if (!isPosSlip) thisRowH = Math.Max(thisRowH, g.MeasureString(val, valueFont).Height);

            g.DrawString(field, labelFont, darkBrush,
                new RectangleF(x, y, labelW, thisRowH), labelFormat);
            if (isPosSlip) {
                var (qtyText, amountText) = SplitReceiptValue(val);
                if (qtyText.Length > 0)
                    g.DrawString(qtyText, valueFont, darkBrush, new RectangleF(qtyX, y, qtyW, thisRowH), qtyFormat);
                g.DrawString(amountText, valueFont, darkBrush,
                    new RectangleF(valueX, y, valueW, thisRowH), valueFormat);
            }
            else {
                DrawValueWithFraction(g, val, valueFont, darkBrush,
                    new RectangleF(valueX, y, valueW, thisRowH), valueFormat);
            }
            y += thisRowH;
            g.DrawLine(dottedPen, x, y, x + pageW, y);
            y += 2;
        }

        y += 6;
        g.DrawLine(rulePen, x, y, x + pageW, y);
        y += 5;

        if (isPosSlip) {
            y += DrawReceiptNote(g, x, pageW, y) + 4;
            g.DrawLine(rulePen, x, y, x + pageW, y); // closes the note like the rule above it
            y += 6;
        }

        using var footerFont = new Font("Segoe UI", 7f);
        g.DrawString("Thank you for your trust!", footerFont, darkBrush,
            new RectangleF(x, y, pageW, 12f), centerFormat);
        y += footerFont.GetHeight(g) + 1;
        g.DrawString($"Printed: {DateTime.Now:dd-MM-yyyy hh:mm tt}", footerFont, grayBrush,
            new RectangleF(x, y, pageW, 12f), centerFormat);
        y += footerFont.GetHeight(g) + 6;

        DrawBrandingFooter(g, x, pageW, y, centerFormat);

        e.HasMorePages = false;
    }

    private static Image? _shopLogo;
    private static bool _shopLogoLoaded;

    private static Image? ShopLogo {
        get {
            if (_shopLogoLoaded) return _shopLogo;
            _shopLogoLoaded = true;
            try {
                var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "wwwroot", "NationalTailor_Logo.png");
                if (File.Exists(path)) {
                    using var fs = new FileStream(path, FileMode.Open, FileAccess.Read);
                    _shopLogo = new Bitmap(Image.FromStream(fs));
                }
            }
            catch { }
            return _shopLogo;
        }
    }

    private static readonly Regex FractionPattern =
        new(@"^(?<whole>\d+\s*[-\s])?(?<num>\d+)\s*/\s*(?<den>\d+)$", RegexOptions.Compiled);

    private static void DrawValueWithFraction(Graphics g, string val, Font font, Brush brush, RectangleF bounds, StringFormat format) {
        var match = FractionPattern.Match(val.Trim());
        if (!match.Success) {
            g.DrawString(val, font, brush, bounds, format);
            return;
        }

        var whole = match.Groups["whole"].Success ? match.Groups["whole"].Value.Trim(' ', '-') : "";
        var num = match.Groups["num"].Value;
        var den = match.Groups["den"].Value;

        using var fracFont = new Font(font.FontFamily, font.Size * 0.62f, font.Style);

        var numSize = g.MeasureString(num, fracFont);
        var denSize = g.MeasureString(den, fracFont);
        var barWidth = Math.Max(numSize.Width, denSize.Width) + 2f;
        var wholeSize = whole.Length > 0 ? g.MeasureString(whole + " ", font) : SizeF.Empty;

        var totalWidth = wholeSize.Width + barWidth;
        var startX = format.Alignment switch {
            StringAlignment.Center => bounds.X + (bounds.Width - totalWidth) / 2f,
            StringAlignment.Far => bounds.X + bounds.Width - totalWidth,
            _ => bounds.X
        };

        var midY = bounds.Y + bounds.Height / 2f;

        if (whole.Length > 0) {
            using var wholeFormat = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center };
            g.DrawString(whole, font, brush, new RectangleF(startX, bounds.Y, wholeSize.Width, bounds.Height), wholeFormat);
        }

        var fracX = startX + wholeSize.Width;
        using var fracCenterFormat = new StringFormat { Alignment = StringAlignment.Center };

        g.DrawString(num, fracFont, brush, new RectangleF(fracX, midY - numSize.Height - 1f, barWidth, numSize.Height), fracCenterFormat);
        using var barPen = new Pen(brush is SolidBrush sb ? sb.Color : Color.Black, 1f);
        g.DrawLine(barPen, fracX + 1f, midY, fracX + barWidth - 1f, midY);
        g.DrawString(den, fracFont, brush, new RectangleF(fracX, midY + 1f, barWidth, denSize.Height), fracCenterFormat);
    }

    // Splits a receipt value into its Qty and Amount columns, for printing only (nothing
    // saved changes): "2 x 1000" -> ("2 x 1000", "2,000"); "7100" -> ("", "7,100").
    // Anything that isn't a number is printed under Amount as it is.
    private static readonly Regex QtyTimesRate =
        new(@"^\s*(?<qty>\d+(?:\.\d+)?)\s*x\s*(?<rate>[\d,]+(?:\.\d+)?)\s*$", RegexOptions.IgnoreCase);

    private static (string Qty, string Amount) SplitReceiptValue(string value) {
        var text = value.Trim();
        var m = QtyTimesRate.Match(text);
        if (m.Success
            && decimal.TryParse(m.Groups["qty"].Value, out var qty)
            && decimal.TryParse(m.Groups["rate"].Value.Replace(",", ""), out var rate))
            return (text, (qty * rate).ToString("N0"));

        return decimal.TryParse(text.Replace(",", ""), out var amount)
            ? ("", amount.ToString("N0"))
            : ("", text);
    }

    // Shop contact details printed under the logo on every slip.
    private static readonly string[] ShopContactLines = {
        "Phone no. 0301-4992304/0335-6165846",
        "Address: Ward no.2, Street no.3, Anarkali Bazar, Shahkot"
    };

    // Shop terms printed at the end of every Cash Receipt.
    private const string ReceiptNote =
        "نوٹ :- کپڑے کے رنگ اور بُر کی گارنٹی صرف تین ماہ تک ہو گی۔\n" +
        "خراب سوٹ کی واپسی بل کے بغیر نہیں ہوگی۔\n" +
        "خریداری سے 15 دن بعد تک سوٹ واپس یا تبدیل کیا جا سکتا ہے۔";

    // Solid black, bold and wrapped to the paper width: thermal printers smear thin or
    // grey text, and on a 58mm roll the lines must break instead of running off the edge.
    private static float DrawReceiptNote(Graphics g, float x, float width, float y) {
        using var noteFont = new Font("Urdu Typesetting", 11f, FontStyle.Bold);
        using var format = new StringFormat(StringFormatFlags.DirectionRightToLeft) {
            Alignment = StringAlignment.Near
        };
        var size = g.MeasureString(ReceiptNote, noteFont, (int)width, format);
        g.DrawString(ReceiptNote, noteFont, Brushes.Black, new RectangleF(x, y, width, size.Height + 2), format);
        return size.Height;
    }

    private static void DrawBrandingFooter(Graphics g, float x, float width, float y, StringFormat format) {
        using var brandFont = new Font("Segoe UI", 6.5f, FontStyle.Bold);
        using var brandBrush = new SolidBrush(Color.Black);
        g.DrawString("For Business Solution Call 03043713001", brandFont, brandBrush,
            new RectangleF(x, y, width, 12f), format);
    }

    private static void DrawInfoRow(Graphics g, Font font,
        Brush dark, Brush gray, float x, float width, ref float y,
        string label, string value, float valueScale = 1f) {
        using var valueFormat = new StringFormat {
            Alignment = StringAlignment.Far,
            Trimming = StringTrimming.EllipsisCharacter
        };

        var isUrdu = value.Any(ch => ch >= 0x0600 && ch <= 0x06FF);
        // valueScale enlarges only the value (used for the customer name); the label keeps its size.
        using var urduFont = new Font(Theme.UrduFontSmall.FontFamily, Theme.UrduFontSmall.Size * valueScale,
            font.Style, Theme.UrduFontSmall.Unit); // follows the label's weight
        using var latinFont = new Font(font.FontFamily, font.Size * valueScale, font.Style, font.Unit);
        var valueFont = isUrdu ? urduFont : latinFont;
        var rowHeight = (isUrdu ? 22f : 14f) * valueScale;

        // A bigger value sits lower on the line, so drop the label to stay level with it.
        var labelY = valueScale > 1f ? y + (valueFont.GetHeight(g) - font.GetHeight(g)) / 2f : y;
        g.DrawString($"{label}:", font, gray, x, labelY);
        g.DrawString(value, valueFont, dark, new RectangleF(x + 42f, y, width - 42f, rowHeight), valueFormat);
        y += (isUrdu ? 21f : 13f) * valueScale;
    }

    // ── Save ─────────────────────────────────────────────────────────────────

    private void BtnSave_Click(object? s, EventArgs e) {
        if (string.IsNullOrWhiteSpace(txtName.Text)) {
            MessageBox.Show("Customer ka naam zaroor likhein!", "National Tailor",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var serial = txtSerial.Text.Trim();
        if (serial.Length > 0 && Database.SerialNumberExists(serial, _customer.Id)) {
            MessageBox.Show($"Serial number '{serial}' pehle se kisi aur customer ka hai." +
                Environment.NewLine + Environment.NewLine + "Koi aur serial number likhein.",
                "National Tailor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            tabControl.SelectedTab = tabInfo;
            txtSerial.Focus();
            txtSerial.SelectAll();
            return;
        }

        _customer.SerialNumber = serial.NullIfEmpty();
        _customer.Name = txtName.Text.Trim();
        _customer.Phone = txtPhone.Text.Trim().NullIfEmpty();
        _customer.Address = txtAddress.Text.Trim().NullIfEmpty();
        _customer.Notes = txtNotes.Text.Trim().NullIfEmpty();
        _order.Measurements.Clear();

        foreach (var (section, panel) in _sectionPanels) {
            foreach (Control row in panel.Controls) {
                if (row is not Panel rowPanel) continue;
                if (Equals(rowPanel.Tag, TotalRowTag) || Equals(rowPanel.Tag, BaaqayaRowTag)) continue;
                TextBox? tField = null, tVal = null, tQty = null;
                var checkedOptions = new List<string>();
                foreach (Control c in rowPanel.Controls) {
                    if (c is TextBox tb) {
                        switch (tb.Tag as string) {
                            case "field": tField = tb; break;
                            case "value": tVal = tb; break;
                            case "qty": tQty = tb; break;
                        }
                    }
                    else if (c is CheckBox { Checked: true } cb) checkedOptions.Add(cb.Text);
                    else if (c is ComboBox { Tag: string tag } scb && tag == StockComboTag
                             && scb.DropDownStyle == ComboBoxStyle.DropDown
                             && TypedComboText(scb) is { Length: > 0 } typedSuit && typedSuit != StockOtherOption)
                        checkedOptions.Add(typedSuit); // the name typed after "Other...", not "Other..." itself
                }

                var fn = tField?.Text.Trim() ?? "";
                if (string.IsNullOrWhiteSpace(fn)) continue;
                _order.Measurements.Add(new Measurement {
                    Section = section,
                    FieldName = fn,
                    Value = tVal?.Text.Trim().NullIfEmpty(),
                    SelectedOptions = checkedOptions.Count > 0 ? string.Join(",", checkedOptions) : null,
                    Quantity = tQty?.Text.Trim().NullIfEmpty()
                });
            }
        }

        // Stock counts are optional, so selling more than the recorded count is allowed
        // without a warning (the count may simply go below zero).
        var stock = ReadStockSelections();

        Database.SaveCustomer(_customer);
        _order.CustomerId = _customer.Id;
        Database.SaveOrder(_order, stock, _customer.Name);
        DialogResult = DialogResult.OK;
        Close();
    }

    private List<StockSelection> ReadStockSelections() {
        var picks = new List<StockSelection>();
        if (!_sectionPanels.TryGetValue("Point Of Sale", out var panel)) return picks;

        foreach (Control row in panel.Controls) {
            if (row is not Panel rowPanel) continue;

            ComboBox? combo = null;
            TextBox? tField = null, tVal = null, tQty = null;
            foreach (Control c in rowPanel.Controls) {
                if (c is ComboBox cb && Equals(cb.Tag, StockComboTag)) combo = cb;
                else if (c is TextBox tb) {
                    switch (tb.Tag as string) {
                        case "field": tField = tb; break;
                        case "value": tVal = tb; break;
                        case "qty": tQty = tb; break;
                    }
                }
            }

            if (combo?.SelectedItem is not StockItem picked) continue;
            if (tField?.Text.Trim() != SuitPurchaseFieldName) continue;

            var qty = 1;
            if (!string.IsNullOrWhiteSpace(tQty?.Text) && int.TryParse(tQty.Text.Trim(), out var parsedQty) && parsedQty > 0)
                qty = parsedQty;

            decimal.TryParse(tVal?.Text.Trim(), out var price);

            picks.Add(new StockSelection { StockItemId = picked.Id, Qty = qty, UnitPrice = price });
        }

        return picks;
    }

}

public static class StringExtensions
{
    public static string? NullIfEmpty(this string s) =>
        string.IsNullOrWhiteSpace(s) ? null : s;
}
