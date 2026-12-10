namespace Xrm.Sdk.PluginRegistration.Forms
{
    using Helpers;
    using Microsoft.Xrm.Sdk;
    using Models;
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Linq;
    using System.Windows.Forms;

    /// <summary>
    /// Picks the managed identity of a plug-in assembly, package or service endpoint, and creates, edits or deletes identities.
    /// The link itself is saved by the caller from <see cref="SelectedIdentity"/>.
    /// </summary>
    public partial class ManagedIdentityForm : Form
    {
        #region Private Fields

        private const string DocsUrl = "https://learn.microsoft.com/power-platform/admin/set-up-managed-identity";

        // Microsoft doesn't document managed identities on service endpoints, so point at the tool's own guide
        public const string ServiceEndpointDocsUrl = "https://github.com/imranakram/PluginRegistration#service-bus-with-a-managed-identity";

        public const string ServiceEndpointHint =
            "The app registration needs the Azure Service Bus Data Sender role, and a federated credential for this endpoint " +
            "from Federated Credential Details after the first post.";
        private const string NoneItem = "(None)";

        // How ManagedIdentityHelper.FindUsages describes an endpoint
        private const string ServiceEndpointUsage = "service endpoint ";

        private readonly Guid? currentIdentityId;
        private readonly string defaultIdentityName;
        private readonly string docsUrl;
        private readonly IOrganizationService service;
        private List<ManagedIdentity> identities = new List<ManagedIdentity>();

        #endregion Private Fields

        #region Public Constructors

        /// <param name="targetDescription">Shown at the top, e.g. "Package: contoso_MyPackage".</param>
        /// <param name="defaultIdentityName">Suggested name for a new identity.</param>
        /// <param name="currentIdentityId">The identity linked today, if any.</param>
        /// <param name="forServiceEndpoint">The identity is for a service endpoint, which needs no signing certificate.</param>
        public ManagedIdentityForm(IOrganizationService service, string targetDescription, string defaultIdentityName, Guid? currentIdentityId,
            bool forServiceEndpoint = false)
        {
            InitializeComponent();

            this.service = service ?? throw new ArgumentNullException(nameof(service));
            this.defaultIdentityName = defaultIdentityName;
            this.currentIdentityId = currentIdentityId;
            lblTarget.Text = targetDescription;

            docsUrl = forServiceEndpoint ? ServiceEndpointDocsUrl : DocsUrl;
            if (forServiceEndpoint)
            {
                lblSigning.Text = ServiceEndpointHint;
                lnkDocs.Text = "How to set up a Service Bus endpoint with a managed identity";
            }
        }

        #endregion Public Constructors

        #region Public Properties

        /// <summary>The identities as they are when the dialog closes, including ones created, edited or deleted here.</summary>
        public IReadOnlyList<ManagedIdentity> Identities => identities;

        /// <summary>Identities deleted in this dialog.</summary>
        public ICollection<Guid> DeletedIdentityIds { get; } = new HashSet<Guid>();

        /// <summary>True when an identity was created, edited or deleted in this dialog.</summary>
        public bool IdentitiesChanged { get; private set; }

        /// <summary>The identity to link, or null to unlink.</summary>
        public ManagedIdentity SelectedIdentity => cboIdentities.SelectedItem as ManagedIdentity;

        #endregion Public Properties

        #region Private Methods

        private void btnDelete_Click(object sender, EventArgs e)
        {
            var identity = SelectedIdentity;
            if (identity == null)
            {
                return;
            }

            // Dataverse doesn't stop the delete: it silently unlinks every assembly, package and endpoint
            List<string> usages = null;
            try
            {
                Cursor = Cursors.WaitCursor;
                usages = ManagedIdentityHelper.FindUsages(service, identity.Id);
            }
            catch (Exception)
            {
                // Still let the user decide; the warning then can't say what uses the identity
            }
            finally
            {
                Cursor = Cursors.Default;
            }

            var answer = MessageBox.Show(this, DeleteWarning(identity, usages),
                "Delete Managed Identity", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes)
            {
                return;
            }

            try
            {
                Cursor = Cursors.WaitCursor;
                ManagedIdentityHelper.Delete(service, identity.Id);
                identities.Remove(identity);
                DeletedIdentityIds.Add(identity.Id);
                IdentitiesChanged = true;
                BindIdentities(null);
            }
            catch (Exception ex)
            {
                ErrorMessageForm.ShowErrorMessageBox(this, "Unable to delete the managed identity.", "Managed Identity", ex);
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        /// <param name="usages">What uses the identity, or null when that couldn't be checked.</param>
        public static string DeleteWarning(ManagedIdentity identity, IReadOnlyCollection<string> usages)
        {
            var question = $"Delete the managed identity '{identity}'?";
            string consequence;
            if (usages == null)
            {
                consequence = "Plug-ins and service endpoints that use it will no longer be able to get tokens.";
            }
            else if (usages.Count == 0)
            {
                consequence = "No plug-in assembly, package or service endpoint uses it.";
            }
            else
            {
                consequence = $"Used by: {string.Join(", ", usages)}.{Environment.NewLine}" +
                    "Dataverse will unlink them, and they will no longer be able to get tokens.";

                // Seen in Dataverse: an endpoint's subject depends on the identity record, so a
                // re-created identity with the same app and tenant still gets a new subject
                if (usages.Any(usage => usage.StartsWith(ServiceEndpointUsage, StringComparison.Ordinal)))
                {
                    consequence += Environment.NewLine + Environment.NewLine +
                        "Linking a new identity later gives these service endpoints new subjects, even with the same app and tenant, " +
                        "so each needs a new federated credential. To change only the app or tenant, consider editing this identity instead: " +
                        "whether an edited identity keeps the subjects hasn't been tested.";
                }
            }

            return question + Environment.NewLine + Environment.NewLine + consequence;
        }

        private void btnEdit_Click(object sender, EventArgs e)
        {
            var identity = SelectedIdentity;
            if (identity == null)
            {
                return;
            }

            using (var dialog = new ManagedIdentityEditForm(service, identity, null))
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    identities[identities.IndexOf(identity)] = dialog.Identity;
                    IdentitiesChanged = true;
                    BindIdentities(dialog.Identity.Id);
                }
            }
        }

        private void btnNew_Click(object sender, EventArgs e)
        {
            using (var dialog = new ManagedIdentityEditForm(service, null, defaultIdentityName))
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    identities.Add(dialog.Identity);
                    identities = identities.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
                    IdentitiesChanged = true;
                    BindIdentities(dialog.Identity.Id);
                }
            }
        }

        private void BindIdentities(Guid? selectId)
        {
            cboIdentities.BeginUpdate();
            cboIdentities.Items.Clear();
            cboIdentities.Items.Add(NoneItem);
            foreach (var identity in identities)
            {
                cboIdentities.Items.Add(identity);
            }

            var selected = selectId.HasValue ? identities.FirstOrDefault(i => i.Id == selectId.Value) : null;
            cboIdentities.SelectedItem = (object)selected ?? NoneItem;
            cboIdentities.EndUpdate();
            UpdateDetails();
        }

        private void cboIdentities_SelectedIndexChanged(object sender, EventArgs e)
        {
            UpdateDetails();
        }

        private void lnkDocs_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            Process.Start(docsUrl);
        }

        private void ManagedIdentityForm_Load(object sender, EventArgs e)
        {
            try
            {
                Cursor = Cursors.WaitCursor;
                identities = ManagedIdentityHelper.RetrieveAll(service);

                // The list only has identities with credential source "managed". Keep a linked identity
                // of another kind in the list, so saving without changes doesn't unlink it.
                if (currentIdentityId.HasValue && identities.All(i => i.Id != currentIdentityId.Value))
                {
                    var current = ManagedIdentityHelper.Retrieve(service, currentIdentityId.Value);
                    if (current != null)
                    {
                        identities.Insert(0, current);
                    }
                }
            }
            catch (Exception ex)
            {
                ErrorMessageForm.ShowErrorMessageBox(this, "Unable to load the managed identities.", "Managed Identity", ex);
                btnOk.Enabled = false;
            }
            finally
            {
                Cursor = Cursors.Default;
            }

            BindIdentities(currentIdentityId);
        }

        private void UpdateDetails()
        {
            var identity = SelectedIdentity;
            btnEdit.Enabled = identity != null;
            btnDelete.Enabled = identity != null;

            if (identity == null)
            {
                lblDetails.Text = "No managed identity. Save to unlink the current one, if any.";
                return;
            }

            lblDetails.Text = string.Join(Environment.NewLine,
                $"Application (client) ID: {identity.ApplicationId}",
                $"Tenant ID: {identity.TenantId}",
                $"Subject scope: {identity.SubjectScope}",
                $"Version: {(identity.Version.HasValue ? identity.Version.ToString() : "(not set)")}");
        }

        #endregion Private Methods
    }
}
