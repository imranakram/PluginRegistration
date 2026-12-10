using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Microsoft.Xrm.Sdk;
using Xrm.Sdk.PluginRegistration.Helpers;
using Xrm.Sdk.PluginRegistration.Models;
using Label = System.Windows.Forms.Label;

namespace Xrm.Sdk.PluginRegistration.Forms
{
    /// <summary>
    /// Shows the values of the federated identity credential that a service endpoint with a managed
    /// identity needs on its app registration, in the order and with the names of the Azure portal's
    /// "Add a credential" page. The subject (Azure's "Value") is read from the endpoint's failed posts.
    /// </summary>
    public sealed class FederatedCredentialForm : Form
    {
        // Azure's limit on a federated credential name
        private const int NameMaximum = 120;

        private readonly IOrganizationService m_service;
        private readonly CrmServiceEndpoint m_endpoint;
        private readonly ICollection<Guid> m_stepIds;

        private readonly TableLayoutPanel m_fields;
        private readonly FlowLayoutPanel m_buttons;
        private readonly TextBox txtIssuer = ReadOnlyText();
        private readonly TextBox txtValue = ReadOnlyText(lines: 4);
        private readonly TextBox txtName = ReadOnlyText();
        private readonly TextBox txtAudience = ReadOnlyText();
        private readonly Label lblStatus = Note();
        private readonly TextBox txtError = ReadOnlyText(lines: 6);
        private readonly Control[] m_errorRow;
        private readonly Control[] m_issuerRow;
        private readonly ToolTip m_toolTip = new ToolTip();
        private readonly Button btnResend = CustomApiFormLayout.Button("Resend Failed Posts");
        private readonly Action<string, DateTime> m_rememberSubject;
        private FederatedSubject m_remembered;
        private List<FederatedCredentialJob> m_resendable = new List<FederatedCredentialJob>();

        /// <param name="stepIds">The steps registered on the endpoint.</param>
        /// <param name="remembered">The subject seen before, kept because Dataverse clears it once a resent post succeeds.</param>
        /// <param name="rememberSubject">Keeps a newly seen subject.</param>
        public FederatedCredentialForm(IOrganizationService service, CrmServiceEndpoint endpoint, ICollection<Guid> stepIds,
            FederatedSubject remembered = null, Action<string, DateTime> rememberSubject = null)
        {
            m_service = service ?? throw new ArgumentNullException(nameof(service));
            m_endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
            m_stepIds = stepIds ?? new Guid[0];
            m_remembered = remembered;
            m_rememberSubject = rememberSubject;

            Text = "Federated Credential Details";
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            ShowIcon = false;
            MinimizeBox = false;
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(720, 520);
            MinimumSize = new Size(600, 300);

            m_fields = CustomApiFormLayout.CreateFields();
            CustomApiFormLayout.AddRow(m_fields, "Endpoint", Note($"{endpoint.Name} ({Address(endpoint.NamespaceAddress, endpoint.Path)})"));
            CustomApiFormLayout.AddRow(m_fields, "Managed identity", Note(endpoint.ManagedIdentityName));
            AddNote(m_fields,
                "In Microsoft Entra ID, open the identity's app registration, then Certificates & secrets > " +
                "Federated credentials > Add credential, and enter:");

            CustomApiFormLayout.AddRow(m_fields, "Federated credential scenario", Note("Other issuer"));

            AddHeading(m_fields, "Connect your account");
            var issuerPanel = WithCopyButton(txtIssuer);
            CustomApiFormLayout.AddRow(m_fields, "Issuer", issuerPanel);
            // The issuer comes from the identity's tenant, so it's hidden while there is none
            m_issuerRow = new[] { m_fields.GetControlFromPosition(0, m_fields.RowCount - 1), issuerPanel };
            CustomApiFormLayout.AddRow(m_fields, "Type", Note("Explicit subject identifier"));
            CustomApiFormLayout.AddRow(m_fields, "Value (Subject)", WithCopyButton(txtValue));
            CustomApiFormLayout.AddRow(m_fields, string.Empty, lblStatus);
            txtError.ScrollBars = ScrollBars.Vertical;
            var errorPanel = WithCopyButton(txtError);
            CustomApiFormLayout.AddRow(m_fields, "Full error", errorPanel);
            m_errorRow = new[] { m_fields.GetControlFromPosition(0, m_fields.RowCount - 1), errorPanel };

            AddHeading(m_fields, "Credential details");
            CustomApiFormLayout.AddRow(m_fields, "Name", WithCopyButton(txtName));
            CustomApiFormLayout.AddRow(m_fields, "Audience", WithCopyButton(txtAudience));
            AddNote(m_fields, "Azure fills in this audience: leave it unchanged.");

            AddHeading(m_fields, "Good to know");
            AddNote(m_fields,
                "Azure calls the subject \"Value\"; Dataverse's errors and the Graph API call it \"subject\". " +
                "It differs for every endpoint and every environment, so each needs its own credential, and it can't be worked out in advance: " +
                "Dataverse only shows it in the error of a failed post.");
            AddNote(m_fields,
                "It also changes when the endpoint is linked to a different identity, or to one that was deleted and created again, " +
                "even with the same app and tenant.");
            AddNote(m_fields,
                "Dataverse retries a post that couldn't get a token a few times, about 5 minutes apart, then marks it Failed. " +
                "Fixing the credential or role later doesn't bring failed posts back: use Resend Failed Posts, or trigger the step again.");
            AddNote(m_fields,
                "After the environment is copied, restored or reset, posts can fail with AADSTS700213. " +
                "Trigger a step, click Refresh, and add the new value as another federated credential.");
            AddNote(m_fields,
                "The app registration also needs the Azure Service Bus Data Sender role on the queue or its namespace. " +
                "Microsoft doesn't document managed identities on service endpoints yet.");

            var content = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            content.Controls.Add(m_fields);
            Controls.Add(content);

            var close = CustomApiFormLayout.Button("Close");
            close.DialogResult = DialogResult.Cancel;
            var refresh = CustomApiFormLayout.Button("Refresh");
            refresh.Click += (sender, args) => LoadStatus();
            btnResend.Enabled = false;
            btnResend.Click += (sender, args) => ResendFailedPosts();
            m_buttons = CustomApiFormLayout.Buttons(close, refresh, btnResend);
            Controls.Add(m_buttons);
            CancelButton = close;
            // Not the issuer box: its text would open selected
            ActiveControl = close;

            txtName.Text = SuggestName(endpoint.Name);
            txtAudience.Text = FederatedCredentialHelper.Audience;
            Load += (sender, args) => LoadStatus();
        }

        /// <summary>
        /// A federated credential name for the endpoint: letters, digits, hyphens and underscores,
        /// starting with a letter or digit, at most 120 characters.
        /// </summary>
        public static string SuggestName(string endpointName)
        {
            var name = new StringBuilder("dataverse-");
            foreach (var character in (endpointName ?? string.Empty).ToLowerInvariant())
            {
                bool allowed = (character >= 'a' && character <= 'z') || (character >= '0' && character <= '9') || character == '_';
                if (allowed)
                {
                    name.Append(character);
                }
                else if (name[name.Length - 1] != '-')
                {
                    name.Append('-');
                }
            }

            var result = name.ToString().TrimEnd('-');
            return result.Length > NameMaximum ? result.Substring(0, NameMaximum).TrimEnd('-') : result;
        }

        /// <summary>
        /// The endpoint's full address: Dataverse stores the namespace with or without a trailing slash.
        /// </summary>
        public static string Address(string namespaceAddress, string path)
        {
            var trimmedNamespace = (namespaceAddress ?? string.Empty).TrimEnd('/');
            var trimmedPath = (path ?? string.Empty).TrimStart('/');
            return trimmedPath.Length == 0 ? trimmedNamespace : trimmedNamespace + "/" + trimmedPath;
        }

        /// <summary>
        /// What to tell the user for each state of the latest post.
        /// </summary>
        public static string Guidance(FederatedCredentialStatus status)
        {
            switch (status.State)
            {
                case FederatedCredentialState.NoJobs:
                    return "No post yet. Register an asynchronous step on this endpoint, trigger it once, then click Refresh. " +
                        "The first post fails, and its error shows the value.";

                case FederatedCredentialState.NoCredential:
                    return "The latest post failed with AADSTS70025: the app registration has no federated credential yet, " +
                        "and Dataverse only shows the value once one exists. Add a credential with the issuer above and a placeholder value " +
                        "such as \"placeholder\", trigger the step again, then click Refresh to see the real value.";

                case FederatedCredentialState.SubjectMismatch:
                    return "The latest post failed with AADSTS700213: no federated credential has the value above. " +
                        "In Azure, edit the credential and paste exactly that value into its Value field. " +
                        "Dataverse retries a waiting post a few times, about 5 minutes apart, and then marks it Failed: " +
                        "after the fix, click Resend Failed Posts or trigger the step again.";

                case FederatedCredentialState.ServiceBusUnauthorized:
                    const string retry = " Then click Resend Failed Posts or trigger the step again: Dataverse doesn't retry this error.";
                    var error = Environment.NewLine + "Error: " + Shorten(FederatedCredentialHelper.ErrorSummary(status.NewestJob) ?? string.Empty, 200);
                    if (status.MissingClaim != null)
                    {
                        // Seen when the role was removed from the app on the queue the path names
                        return "The token exchange worked, so the federated credential is right, but Service Bus says the app lacks the " +
                            $"'{status.MissingClaim}' permission on {status.Resource ?? "the queue"}. " +
                            "Give the app registration the Azure Service Bus Data Sender role on that queue or its namespace " +
                            "(a new role can take a few minutes)." + retry + error;
                    }

                    // Seen when the path names a queue the app has no role on
                    return "The token exchange worked, so the federated credential is right, but Service Bus refused the token (401). " +
                        "Check the path first: it may name a different queue than the one the app has a role on, or one that doesn't exist. " +
                        "Otherwise check that the app registration has the Azure Service Bus Data Sender role on this queue or its namespace " +
                        "(a new role can take a few minutes)." + retry + error;

                case FederatedCredentialState.NoIdentity:
                    return "The latest post failed because the endpoint had no managed identity: it was deleted, which unlinks it. " +
                        "Posts that fail this way aren't retried. The endpoint has an identity now, which gives it a new value: " +
                        "trigger the step and click Refresh to see it, then add it as a federated credential.";

                case FederatedCredentialState.Running:
                    return "The latest post is queued or running. Click Refresh in a moment to see how it went.";

                case FederatedCredentialState.Succeeded:
                    return "The latest post succeeded: the federated credential works." +
                        (status.Subject == null ? string.Empty : " The value above came from an earlier failed post, and is the one the credential holds.");

                default:
                    var summary = FederatedCredentialHelper.ErrorSummary(status.NewestJob);
                    return "The latest post hasn't succeeded" +
                        (string.IsNullOrWhiteSpace(summary) ? ", and has no error message yet." : ":" + Environment.NewLine + Shorten(summary, 400));
            }
        }

        private void LoadStatus()
        {
            try
            {
                Cursor = Cursors.WaitCursor;

                ManagedIdentity identity = null;
                if (m_endpoint.ManagedIdentityId.HasValue)
                {
                    identity = ManagedIdentityHelper.Retrieve(m_service, m_endpoint.ManagedIdentityId.Value);
                }

                txtIssuer.Text = identity != null ? FederatedCredentialHelper.Issuer(identity.TenantId) : string.Empty;

                var jobs = FederatedCredentialHelper.RetrieveRecentJobs(m_service, m_stepIds);
                var status = FederatedCredentialHelper.Analyze(jobs);
                var note = RememberSubject(status);
                txtValue.Text = status.Subject ?? string.Empty;
                lblStatus.Text = identity == null
                    ? NoIdentityGuidance(status)
                    : Guidance(status) + note;
                foreach (var control in m_issuerRow)
                {
                    control.Visible = identity != null;
                }

                var failed = status.NewestJob != null && status.State != FederatedCredentialState.Succeeded && status.State != FederatedCredentialState.Running
                    && !string.IsNullOrWhiteSpace(status.NewestJob.Message);
                // Dataverse separates the lines with LF only, which a TextBox doesn't break on
                txtError.Text = failed ? System.Text.RegularExpressions.Regex.Replace(status.NewestJob.Message.Trim(), "\r?\n", Environment.NewLine) : string.Empty;
                ScrollToError(txtError);
                foreach (var control in m_errorRow)
                {
                    control.Visible = failed;
                }

                m_resendable = FederatedCredentialHelper.Resendable(jobs);
                // Without an identity a resent post fails again straight away
                btnResend.Enabled = m_resendable.Count > 0 && identity != null;
                btnResend.Text = m_resendable.Count > 0 ? $"Resend Failed Posts ({m_resendable.Count})" : "Resend Failed Posts";
                m_toolTip.SetToolTip(btnResend, identity == null ? "Link a managed identity first" : null);
            }
            catch (Exception ex)
            {
                ErrorMessageForm.ShowErrorMessageBox(this, "Unable to read the endpoint's system jobs.", Text, ex);
            }
            finally
            {
                Cursor = Cursors.Default;
                FitHeight();
            }
        }

        /// <summary>
        /// The endpoint has no identity: it was deleted, which silently unlinks it. Adds the error of the
        /// latest failed post, which the guidance would otherwise hide.
        /// </summary>
        public static string NoIdentityGuidance(FederatedCredentialStatus status)
        {
            var text = "The endpoint has no managed identity, so every post fails at once, without retries. " +
                "Choose one in Update Service Endpoint first. A new identity gives the endpoint a new value, so it needs a new federated credential.";
            var failed = status?.NewestJob != null
                && status.State != FederatedCredentialState.Succeeded && status.State != FederatedCredentialState.Running;
            var summary = failed ? FederatedCredentialHelper.ErrorSummary(status.NewestJob) : null;
            return string.IsNullOrWhiteSpace(summary) ? text : text + Environment.NewLine + "Error: " + Shorten(summary, 200);
        }

        /// <summary>
        /// Shows the error itself rather than the plug-in trace header above it.
        /// </summary>
        private static void ScrollToError(TextBox box)
        {
            var start = box.Text.IndexOf("Error Message:", StringComparison.Ordinal);
            if (start < 0)
            {
                return;
            }

            box.SelectionStart = start;
            box.SelectionLength = 0;
            box.ScrollToCaret();
        }

        /// <summary>
        /// Keeps the subject the jobs show, or falls back to the one seen before: Dataverse clears a job's
        /// message once a resent post succeeds. Returns a note on where a remembered subject came from.
        /// </summary>
        private string RememberSubject(FederatedCredentialStatus status)
        {
            if (status.Subject != null)
            {
                if (m_remembered == null || m_remembered.Subject != status.Subject)
                {
                    var seenOn = status.SubjectSeenOn ?? DateTime.Now;
                    m_remembered = new FederatedSubject { EndpointId = m_endpoint.ServiceEndpointId, Subject = status.Subject, SeenOn = seenOn };
                    m_rememberSubject?.Invoke(status.Subject, seenOn);
                }

                return string.Empty;
            }

            if (string.IsNullOrEmpty(m_remembered?.Subject))
            {
                return string.Empty;
            }

            status.Subject = m_remembered.Subject;
            status.SubjectSeenOn = m_remembered.SeenOn;
            return Environment.NewLine + Environment.NewLine +
                $"No system job shows the value any more. It's the one this tool saw on {m_remembered.SeenOn.ToLocalTime():g}; " +
                "if the environment was copied, restored or reset since, it may have changed.";
        }

        private void ResendFailedPosts()
        {
            if (m_resendable.Count == 0)
            {
                return;
            }

            var oldest = m_resendable.Min(job => job.CreatedOn ?? DateTime.MaxValue);
            var question = $"Post {m_resendable.Count} failed or waiting message(s) to Service Bus again?" + Environment.NewLine + Environment.NewLine +
                "These are the posts since the endpoint last worked" +
                (oldest == DateTime.MaxValue ? "." : $", the oldest from {oldest.ToLocalTime():g}.") +
                " Each carries the data as it was when its step ran.";
            if (MessageBox.Show(this, question, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            try
            {
                Cursor = Cursors.WaitCursor;
                FederatedCredentialHelper.Resend(m_service, m_resendable);
            }
            catch (Exception ex)
            {
                ErrorMessageForm.ShowErrorMessageBox(this, "Unable to resend the failed posts.", Text, ex);
            }
            finally
            {
                Cursor = Cursors.Default;
            }

            LoadStatus();
        }

        /// <summary>
        /// Sizes the dialog to its content, as far as the screen allows: the status text changes length.
        /// </summary>
        private void FitHeight()
        {
            int wanted = m_fields.GetPreferredSize(new Size(ClientSize.Width, 0)).Height + m_buttons.Height;
            int available = Screen.FromControl(this).WorkingArea.Height - (Height - ClientSize.Height);
            // Room for the content panel's border, so no scroll bar appears and narrows the notes
            wanted += 16;
            ClientSize = new Size(ClientSize.Width, Math.Min(wanted, available));
        }

        private static void AddHeading(TableLayoutPanel fields, string text)
        {
            var heading = new Label
            {
                Text = text,
                AutoSize = true,
                Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold),
                Margin = new Padding(0, 14, 0, 4)
            };
            AddSpanning(fields, heading);
        }

        private static void AddNote(TableLayoutPanel fields, string text)
        {
            var note = Note(text, 690);
            note.Margin = new Padding(0, 4, 0, 4);
            AddSpanning(fields, note);
        }

        private static void AddSpanning(TableLayoutPanel fields, Control control)
        {
            int row = fields.RowCount++;
            fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            fields.Controls.Add(control, 0, row);
            fields.SetColumnSpan(control, 2);
        }

        private static string Shorten(string text, int maximum)
        {
            return text.Length <= maximum ? text : text.Substring(0, maximum).TrimEnd() + "...";
        }

        private static Label Note(string text = null, int width = 500)
        {
            return new Label { AutoSize = true, MaximumSize = new Size(width, 0), UseMnemonic = false, Text = text ?? string.Empty };
        }

        private static TextBox ReadOnlyText(int lines = 1)
        {
            // The subject is one long path: wrap it, like Azure does, so it can be checked at a glance
            return new TextBox
            {
                ReadOnly = true,
                Dock = DockStyle.Fill,
                Multiline = lines > 1,
                WordWrap = lines > 1,
                Height = lines > 1 ? 20 + 15 * (lines - 1) + 8 : 23
            };
        }

        private static Control WithCopyButton(TextBox box)
        {
            var copy = new Button { Text = "Copy", Location = new Point(6, 0), Size = new Size(70, 25) };
            copy.Click += (sender, args) =>
            {
                if (box.TextLength > 0)
                {
                    Clipboard.SetText(box.Text);
                }
            };

            var side = new Panel { Dock = DockStyle.Right, Width = 76 };
            side.Controls.Add(copy);

            var panel = new Panel { Height = Math.Max(box.Height, 25) };
            panel.Controls.Add(box);
            panel.Controls.Add(side);
            return panel;
        }
    }
}
