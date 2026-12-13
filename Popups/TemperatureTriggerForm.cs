
using System;
using System.Data;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace WinFormsApp2.Popups
{
    public partial class TriggerDetailsForm : Form
    {
        private CheckBox chkEnabled;

        private TextBox txtConditionValue;

        private DateTimePicker dtpTriggerTime;

        private bool isLoading = false;

        private bool loadSucceeded = false;


        // ==========================================
        // CONSTRUCTOR
        // ==========================================

        public TriggerDetailsForm()
        {
            InitializeComponent();
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this, popup: true);

            InitializeTriggerForm();
        }


        // ==========================================
        // INITIALIZE FORM
        // ==========================================

        [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(chkEnabled), nameof(txtConditionValue), nameof(dtpTriggerTime))]
        private void InitializeTriggerForm()
        {
            lblCondition.Text = "Trigger Type";

            btnsave.BackColor =
                Color.FromArgb(112, 72, 220);

            btnsave.Click += BtnSave_Click;

            CancelButton = btnCancel;

            AcceptButton = btnsave;

            cmbTriggerType.Items.Clear();

            cmbTriggerType.Items.AddRange(
                new object[]
                {
                    "Time",
                    "Location",
                    "Motion",
                    "Door",
                    "Temperature",
                    "Humidity",
                    "Light Level"
                }
            );


            // ======================================
            // ENABLE / DISABLE CHECKBOX
            // ======================================

            chkEnabled = new CheckBox
            {
                Text = "Enable Trigger",

                ForeColor = Color.White,

                BackColor = Color.Transparent,

                Location = new Point(25, 320),

                AutoSize = true,

                Checked = true
            };

            Controls.Add(chkEnabled);


            // ======================================
            // TEXT CONDITION VALUE
            // ======================================

            txtConditionValue = new TextBox
            {
                Location = numericUpDown1.Location,

                Size = numericUpDown1.Size,

                BackColor =
                    Color.FromArgb(48, 54, 93),

                ForeColor = Color.White,

                MaxLength = 200,

                Visible = false
            };

            Controls.Add(txtConditionValue);


            // ======================================
            // TIME PICKER
            // ======================================

            dtpTriggerTime = new DateTimePicker
            {
                Location = numericUpDown1.Location,

                Size = numericUpDown1.Size,

                Format = DateTimePickerFormat.Custom,

                CustomFormat = "hh:mm tt",

                ShowUpDown = true,

                Value = DateTime.Today.AddHours(8),

                Visible = false
            };

            Controls.Add(dtpTriggerTime);


            // ======================================
            // ADJUST FORM HEIGHT
            // ======================================

            ClientSize = new Size(479, 435);

            btnCancel.Location =
                new Point(150, 375);

            btnsave.Location =
                new Point(286, 375);


            // ======================================
            // EVENTS
            // ======================================

            cmbTriggerType.SelectedIndexChanged +=
                CmbTriggerType_SelectedIndexChanged;

            SetTriggerType("Time");
        }


        // ==========================================
        // NORMALIZE TRIGGER TYPE
        // ==========================================

        private string NormalizeTriggerType(
            string triggerType)
        {
            string value = triggerType
                .Trim()
                .ToLowerInvariant();

            if (value.Contains("temperature"))
                return "Temperature";

            if (value.Contains("humidity"))
                return "Humidity";

            if (value.Contains("light"))
                return "Light Level";

            if (value.Contains("location"))
                return "Location";

            if (value.Contains("motion"))
                return "Motion";

            if (value.Contains("door") ||
                value.Contains("window"))
                return "Door";

            if (value.Contains("time") ||
                value.Contains("schedule"))
                return "Time";

            return "";
        }


        // ==========================================
        // SET TRIGGER TYPE
        // ==========================================

        public void SetTriggerType(
            string triggerType)
        {
            string normalizedType =
                NormalizeTriggerType(triggerType);

            if (string.IsNullOrEmpty(normalizedType))
            {
                loadSucceeded = false;

                btnsave.Enabled = false;

                MessageBox.Show(
                    "This trigger type is not supported."
                );

                return;
            }

            isLoading = true;

            try
            {
                cmbTriggerType.SelectedItem =
                    normalizedType;

                lblTitle.Text =
                    normalizedType + " Trigger";

                ConfigureTriggerControls();

                LoadTrigger();
            }
            finally
            {
                isLoading = false;
            }
        }


        // ==========================================
        // TRIGGER TYPE CHANGED
        // ==========================================

        private void CmbTriggerType_SelectedIndexChanged(
            object? sender,
            EventArgs e)
        {
            if (isLoading)
                return;

            string triggerType =
                cmbTriggerType.SelectedItem?
                    .ToString() ?? "";

            SetTriggerType(triggerType);
        }


        // ==========================================
        // CONFIGURE DYNAMIC CONTROLS
        // ==========================================

        private void ConfigureTriggerControls()
        {
            string triggerType =
                cmbTriggerType.SelectedItem?
                    .ToString() ?? "";

            cmbCondition.Items.Clear();

            numericUpDown1.Visible = false;

            txtConditionValue.Visible = false;

            dtpTriggerTime.Visible = false;

            lblTemperature.Visible = false;

            txtConditionValue.Clear();

            chkEnabled.Checked = true;


            switch (triggerType)
            {
                case "Time":

                    cmbCondition.Items.AddRange(
                        new object[]
                        {
                            "At",
                            "Before",
                            "After"
                        }
                    );

                    lblTemperature.Text =
                        "Trigger Time";

                    lblTemperature.Visible = true;

                    dtpTriggerTime.Visible = true;

                    dtpTriggerTime.Value =
                        DateTime.Today.AddHours(8);

                    break;


                case "Location":

                    cmbCondition.Items.AddRange(
                        new object[]
                        {
                            "Arrive",
                            "Leave"
                        }
                    );

                    lblTemperature.Text =
                        "Location";

                    lblTemperature.Visible = true;

                    txtConditionValue.Visible = true;

                    txtConditionValue.PlaceholderText =
                        "Enter location name";

                    break;


                case "Motion":

                    cmbCondition.Items.AddRange(
                        new object[]
                        {
                            "Detected",
                            "Not Detected"
                        }
                    );

                    break;


                case "Door":

                    cmbCondition.Items.AddRange(
                        new object[]
                        {
                            "Opened",
                            "Closed"
                        }
                    );

                    break;


                case "Temperature":

                    ConfigureNumericTrigger(
                        "Temperature (°C)",
                        -20,
                        60,
                        28,
                        1
                    );

                    break;


                case "Humidity":

                    ConfigureNumericTrigger(
                        "Humidity (%)",
                        0,
                        100,
                        60,
                        1
                    );

                    break;


                case "Light Level":

                    ConfigureNumericTrigger(
                        "Light Level (Lux)",
                        0,
                        100000,
                        300,
                        0
                    );

                    break;
            }

            if (cmbCondition.Items.Count > 0)
            {
                cmbCondition.SelectedIndex = 0;
            }
        }


        // ==========================================
        // CONFIGURE NUMERIC TRIGGERS
        // ==========================================

        private void ConfigureNumericTrigger(
            string label,
            decimal minimum,
            decimal maximum,
            decimal defaultValue,
            int decimalPlaces)
        {
            cmbCondition.Items.AddRange(
                new object[]
                {
                    "Above",
                    "Below"
                }
            );

            lblTemperature.Text = label;

            lblTemperature.Visible = true;

            numericUpDown1.Visible = true;

            numericUpDown1.Minimum = minimum;

            numericUpDown1.Maximum = maximum;

            numericUpDown1.DecimalPlaces =
                decimalPlaces;

            numericUpDown1.Increment =
                decimalPlaces == 0 ? 1m : 0.5m;

            numericUpDown1.Value = defaultValue;
        }


        // ==========================================
        // LOAD TRIGGER FROM DATABASE
        // ==========================================

        private void LoadTrigger()
        {
            loadSucceeded = false;

            btnsave.Enabled = false;

            if (!UserSession.IsLoggedIn)
                return;

            try
            {
                string triggerType =
                    cmbTriggerType.SelectedItem?
                        .ToString() ?? "";

                DataTable dt =
                    DatabaseHelper.ExecuteQuery(
                        @"
                        SELECT TOP (1)
                            TriggerID,
                            TriggerType,
                            ConditionOperator,
                            ThresholdValue,
                            ConditionValue,
                            IsEnabled

                        FROM dbo.AutomationTriggers

                        WHERE UserID = @UserID

                        AND TriggerType = @TriggerType

                        ORDER BY TriggerID DESC;
                        ",

                        new SqlParameter(
                            "@UserID",
                            SqlDbType.Int
                        )
                        {
                            Value = UserSession.UserID
                        },

                        new SqlParameter(
                            "@TriggerType",
                            SqlDbType.NVarChar,
                            50
                        )
                        {
                            Value = triggerType
                        }
                    );

                if (dt.Rows.Count > 0)
                {
                    DataRow row = dt.Rows[0];

                    string condition =
                        row["ConditionOperator"]
                            .ToString() ?? "";

                    if (cmbCondition.Items.Contains(
                        condition))
                    {
                        cmbCondition.SelectedItem =
                            condition;
                    }

                    chkEnabled.Checked =
                        Convert.ToBoolean(
                            row["IsEnabled"]
                        );


                    // ==============================
                    // LOAD NUMERIC VALUE
                    // ==============================

                    if (IsNumericTrigger(triggerType) &&
                        row["ThresholdValue"] !=
                        DBNull.Value)
                    {
                        decimal value =
                            Convert.ToDecimal(
                                row["ThresholdValue"]
                            );

                        numericUpDown1.Value =
                            Math.Clamp(
                                value,
                                numericUpDown1.Minimum,
                                numericUpDown1.Maximum
                            );
                    }


                    // ==============================
                    // LOAD LOCATION
                    // ==============================

                    if (triggerType == "Location")
                    {
                        txtConditionValue.Text =
                            row["ConditionValue"]
                                .ToString() ?? "";
                    }


                    // ==============================
                    // LOAD TIME
                    // ==============================

                    if (triggerType == "Time")
                    {
                        string savedTime =
                            row["ConditionValue"]
                                .ToString() ?? "";

                        if (TimeSpan.TryParseExact(
                            savedTime,
                            @"hh\:mm",
                            CultureInfo.InvariantCulture,
                            out TimeSpan time))
                        {
                            dtpTriggerTime.Value =
                                DateTime.Today.Add(time);
                        }
                    }
                }

                loadSucceeded = true;

                btnsave.Enabled = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Unable to load trigger:\n" +
                    ex.Message,

                    "Database Error",

                    MessageBoxButtons.OK,

                    MessageBoxIcon.Error
                );
            }
        }


        // ==========================================
        // NUMERIC TRIGGER CHECK
        // ==========================================

        private bool IsNumericTrigger(
            string triggerType)
        {
            return triggerType == "Temperature" ||
                   triggerType == "Humidity" ||
                   triggerType == "Light Level";
        }


        // ==========================================
        // SAVE TRIGGER
        // ==========================================

        private void BtnSave_Click(
            object? sender,
            EventArgs e)
        {
            if (!UserSession.IsLoggedIn)
            {
                MessageBox.Show(
                    "Please log in first."
                );

                return;
            }

            if (!loadSucceeded)
            {
                MessageBox.Show(
                    "Trigger settings could not be loaded."
                );

                return;
            }

            if (cmbTriggerType.SelectedItem == null)
            {
                MessageBox.Show(
                    "Please select a trigger type."
                );

                return;
            }

            if (cmbCondition.SelectedItem == null)
            {
                MessageBox.Show(
                    "Please select a condition."
                );

                return;
            }

            string triggerType =
                cmbTriggerType.SelectedItem
                    .ToString() ?? "";

            string conditionOperator =
                cmbCondition.SelectedItem
                    .ToString() ?? "";

            decimal? thresholdValue = null;

            string? conditionValue = null;

            bool isEnabled = chkEnabled.Checked;


            // ======================================
            // NUMERIC TRIGGERS
            // ======================================

            if (IsNumericTrigger(triggerType))
            {
                thresholdValue =
                    numericUpDown1.Value;
            }


            // ======================================
            // LOCATION TRIGGER
            // ======================================

            if (triggerType == "Location")
            {
                conditionValue =
                    txtConditionValue.Text.Trim();

                if (string.IsNullOrWhiteSpace(
                    conditionValue))
                {
                    MessageBox.Show(
                        "Please enter a location."
                    );

                    txtConditionValue.Focus();

                    return;
                }
            }


            // ======================================
            // TIME TRIGGER
            // ======================================

            if (triggerType == "Time")
            {
                conditionValue =
                    dtpTriggerTime.Value.ToString(
                        "HH:mm",
                        CultureInfo.InvariantCulture
                    );
            }


            // ======================================
            // DATABASE TRANSACTION
            // ======================================

            btnsave.Enabled = false;

            try
            {
                using SqlConnection connection =
                    DatabaseConnection.GetConnection();

                connection.Open();

                using SqlTransaction transaction =
                    connection.BeginTransaction(
                        IsolationLevel.Serializable
                    );

                try
                {
                    string query = @"

                        DECLARE @TriggerID INT;

                        SELECT TOP (1)
                            @TriggerID = TriggerID

                        FROM dbo.AutomationTriggers
                        WITH (UPDLOCK, HOLDLOCK)

                        WHERE UserID = @UserID

                        AND TriggerType = @TriggerType

                        ORDER BY TriggerID DESC;


                        IF @TriggerID IS NOT NULL

                        BEGIN

                            UPDATE dbo.AutomationTriggers

                            SET
                                ConditionOperator =
                                    @ConditionOperator,

                                ThresholdValue =
                                    @ThresholdValue,

                                ConditionValue =
                                    @ConditionValue,

                                IsEnabled =
                                    @IsEnabled

                            WHERE TriggerID = @TriggerID

                            AND UserID = @UserID;

                        END

                        ELSE

                        BEGIN

                            INSERT INTO
                                dbo.AutomationTriggers
                            (
                                UserID,
                                TriggerType,
                                ConditionOperator,
                                ThresholdValue,
                                ConditionValue,
                                IsEnabled,
                                CreatedAt
                            )

                            VALUES
                            (
                                @UserID,
                                @TriggerType,
                                @ConditionOperator,
                                @ThresholdValue,
                                @ConditionValue,
                                @IsEnabled,
                                SYSDATETIME()
                            );

                        END;
                    ";

                    using SqlCommand command =
                        new SqlCommand(
                            query,
                            connection,
                            transaction
                        );

                    command.Parameters.Add(
                        "@UserID",
                        SqlDbType.Int
                    ).Value = UserSession.UserID;

                    command.Parameters.Add(
                        "@TriggerType",
                        SqlDbType.NVarChar,
                        50
                    ).Value = triggerType;

                    command.Parameters.Add(
                        "@ConditionOperator",
                        SqlDbType.NVarChar,
                        30
                    ).Value = conditionOperator;


                    SqlParameter thresholdParameter =
                        command.Parameters.Add(
                            "@ThresholdValue",
                            SqlDbType.Decimal
                        );

                    thresholdParameter.Precision = 18;

                    thresholdParameter.Scale = 2;

                    thresholdParameter.Value =
                        thresholdValue.HasValue
                            ? (object)thresholdValue.Value
                            : DBNull.Value;


                    command.Parameters.Add(
                        "@ConditionValue",
                        SqlDbType.NVarChar,
                        200
                    ).Value =
                        conditionValue != null
                            ? (object)conditionValue
                            : DBNull.Value;


                    command.Parameters.Add(
                        "@IsEnabled",
                        SqlDbType.Bit
                    ).Value = isEnabled;


                    command.ExecuteNonQuery();

                    transaction.Commit();
                }
                catch
                {
                    transaction.Rollback();

                    throw;
                }

                DialogResult = DialogResult.OK;

                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Unable to save trigger:\n" +
                    ex.Message,

                    "Database Error",

                    MessageBoxButtons.OK,

                    MessageBoxIcon.Error
                );
            }
            finally
            {
                btnsave.Enabled = loadSucceeded;
            }
        }
    }
}
