
using System;
using System.Data;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;

namespace WinFormsApp2.Popups
{
    public partial class CreateRuleForm : Form
    {
        public CreateRuleForm()
        {
            InitializeComponent();
            lblSubtitle.Top = lblTitle.Bottom + 2;
            WinFormsApp2.Controls.RoundedUIHelper.ApplyToForm(this, popup: true);

            StartPosition = FormStartPosition.CenterParent;

            Text = "Create New Rule";

            txtRuleName.MaxLength = 100;
            txtCondition.MaxLength = 200;

            txtRuleName.ForeColor = Color.White;
            txtCondition.ForeColor = Color.White;

            cmbTrigger.ForeColor = Color.White;
            cmbAction.ForeColor = Color.White;

            chkEnabled.ForeColor = Color.White;
            chkEnabled.Checked = true;

            btnCreate.BackColor =
                Color.FromArgb(112, 72, 220);

            btnCreate.UseVisualStyleBackColor = false;

            btnCancel.DialogResult = DialogResult.Cancel;

            CancelButton = btnCancel;
            AcceptButton = btnCreate;

            btnCreate.Click += btnCreate_Click;

            cmbTrigger.SelectedIndexChanged +=
                cmbTrigger_SelectedIndexChanged;

            if (cmbTrigger.Items.Count > 0)
                cmbTrigger.SelectedIndex = 0;

            if (cmbAction.Items.Count > 0)
                cmbAction.SelectedIndex = 0;

            UpdateConditionPlaceholder();
        }


        // ==========================================
        // TRIGGER CONDITION
        // ==========================================

        private void cmbTrigger_SelectedIndexChanged(
            object? sender, EventArgs e)
        {
            UpdateConditionPlaceholder();
        }

        private void UpdateConditionPlaceholder()
        {
            switch (cmbTrigger.Text)
            {
                case "Time / Schedule":
                    txtCondition.PlaceholderText =
                        "Example: 07:00 AM";
                    break;

                case "Location":
                    txtCondition.PlaceholderText =
                        "Example: Nobody is home";
                    break;

                case "Motion Detection":
                    txtCondition.PlaceholderText =
                        "Example: Motion detected";
                    break;

                case "Door / Window":
                    txtCondition.PlaceholderText =
                        "Example: Door opened";
                    break;

                case "Temperature":
                    txtCondition.PlaceholderText =
                        "Example: Above 28 C";
                    break;

                case "Humidity":
                    txtCondition.PlaceholderText =
                        "Example: Above 70%";
                    break;

                case "Light Level":
                    txtCondition.PlaceholderText =
                        "Example: Below 30%";
                    break;

                default:
                    txtCondition.PlaceholderText =
                        "Enter condition";
                    break;
            }
        }


        // ==========================================
        // CREATE AUTOMATION RULE
        // ==========================================

        private void btnCreate_Click(
            object? sender, EventArgs e)
        {
            if (!UserSession.IsLoggedIn)
            {
                MessageBox.Show(
                    "Please login first.",
                    "Login Required",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning
                );

                return;
            }

            string ruleName =
                txtRuleName.Text.Trim();

            string triggerType =
                cmbTrigger.Text.Trim();

            string conditionValue =
                txtCondition.Text.Trim();

            string actionType =
                cmbAction.Text.Trim();

            bool isEnabled =
                chkEnabled.Checked;


            // ======================================
            // VALIDATION
            // ======================================

            if (string.IsNullOrWhiteSpace(ruleName))
            {
                MessageBox.Show(
                    "Please enter a rule name.",
                    "Validation",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning
                );

                txtRuleName.Focus();
                return;
            }

            if (cmbTrigger.SelectedIndex == -1)
            {
                MessageBox.Show(
                    "Please select a trigger type.",
                    "Validation",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning
                );

                cmbTrigger.Focus();
                return;
            }

            if (string.IsNullOrWhiteSpace(conditionValue))
            {
                MessageBox.Show(
                    "Please enter a condition.",
                    "Validation",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning
                );

                txtCondition.Focus();
                return;
            }

            if (cmbAction.SelectedIndex == -1)
            {
                MessageBox.Show(
                    "Please select an action.",
                    "Validation",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning
                );

                cmbAction.Focus();
                return;
            }


            // ======================================
            // INSERT INTO DATABASE
            // ======================================

            btnCreate.Enabled = false;

            try
            {
                string query = @"
                    INSERT INTO dbo.AutomationRules
                    (
                        UserID,
                        RuleName,
                        TriggerType,
                        ConditionValue,
                        ActionType,
                        ActionValue,
                        DeviceID,
                        IsEnabled,
                        CreatedAt
                    )
                    VALUES
                    (
                        @UserID,
                        @RuleName,
                        @TriggerType,
                        @ConditionValue,
                        @ActionType,
                        NULL,
                        NULL,
                        @IsEnabled,
                        SYSDATETIME()
                    );";

                int rowsAffected =
                    DatabaseHelper.ExecuteNonQuery(
                        query,

                        new SqlParameter(
                            "@UserID",
                            SqlDbType.Int
                        )
                        {
                            Value = UserSession.UserID
                        },

                        new SqlParameter(
                            "@RuleName",
                            SqlDbType.NVarChar,
                            100
                        )
                        {
                            Value = ruleName
                        },

                        new SqlParameter(
                            "@TriggerType",
                            SqlDbType.NVarChar,
                            50
                        )
                        {
                            Value = triggerType
                        },

                        new SqlParameter(
                            "@ConditionValue",
                            SqlDbType.NVarChar,
                            200
                        )
                        {
                            Value = conditionValue
                        },

                        new SqlParameter(
                            "@ActionType",
                            SqlDbType.NVarChar,
                            100
                        )
                        {
                            Value = actionType
                        },

                        new SqlParameter(
                            "@IsEnabled",
                            SqlDbType.Bit
                        )
                        {
                            Value = isEnabled
                        }
                    );

                if (rowsAffected <= 0)
                {
                    throw new Exception(
                        "The rule could not be saved."
                    );
                }

                // Close without a success MessageBox
                DialogResult = DialogResult.OK;

                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Unable to create rule: " +
                    ex.Message,

                    "Database Error",

                    MessageBoxButtons.OK,

                    MessageBoxIcon.Error
                );
            }
            finally
            {
                btnCreate.Enabled = true;
            }
        }
    }
}
