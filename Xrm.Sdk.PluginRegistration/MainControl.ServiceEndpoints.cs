using System.Linq;
using System.Windows.Forms;
using Xrm.Sdk.PluginRegistration.Controls;
using Xrm.Sdk.PluginRegistration.Forms;
using Xrm.Sdk.PluginRegistration.Wrappers;
using XrmToolBox.Extensibility;

namespace Xrm.Sdk.PluginRegistration
{
    public partial class MainControl
    {
        private ToolStripMenuItem tsmiFederatedCredential;

        private void InitializeServiceEndpointMenus()
        {
            // Runs after the toolbar images load, so it can share the managed identity icon.
            tsmiFederatedCredential = new ToolStripMenuItem("Federated Credential Details...", tsmiManagedIdentity.Image, (sender, args) => ShowFederatedCredential())
            {
                Name = "tsmiFederatedCredential",
                Visible = false,
                ToolTipText = "Show the federated credential the endpoint's managed identity needs, with the subject from its failed posts"
            };
            mnuContextNode.Items.Insert(mnuContextNode.Items.IndexOf(tsmiManagedIdentity) + 1, tsmiFederatedCredential);
        }

        /// <summary>
        /// Only service endpoints that authenticate with a managed identity need a federated credential.
        /// </summary>
        private static bool NeedsFederatedCredential(ICrmTreeNode node, bool managedIdentitySupported)
        {
            return managedIdentitySupported
                && node is CrmServiceEndpoint endpoint
                && endpoint.AuthType == CrmServiceEndpointAuthType.ManagedIdentity;
        }

        private void ShowFederatedCredential()
        {
            if (!(trvPlugins.SelectedNode is CrmServiceEndpoint endpoint) || !NeedsFederatedCredential(endpoint, IsManagedIdentitySupported))
            {
                return;
            }

            var stepIds = endpoint.NodeChildren.OfType<CrmPluginStep>().Select(step => step.StepId).ToList();
            var remembered = m_settings?.FederatedSubjects?.FirstOrDefault(subject => subject.EndpointId == endpoint.ServiceEndpointId);
            using (var dialog = new FederatedCredentialForm(Service, endpoint, stepIds, remembered,
                (subject, seenOn) => RememberFederatedSubject(endpoint.ServiceEndpointId, subject, seenOn)))
            {
                dialog.ShowDialog(ParentForm);
            }
        }

        /// <summary>
        /// Keeps the subject per connection: Dataverse clears it from the job once a resent post succeeds.
        /// </summary>
        private void RememberFederatedSubject(System.Guid endpointId, string subject, System.DateTime seenOn)
        {
            if (m_settings == null || ConnectionDetail == null)
            {
                return;
            }

            if (m_settings.FederatedSubjects == null)
            {
                m_settings.FederatedSubjects = new System.Collections.Generic.List<FederatedSubject>();
            }

            m_settings.FederatedSubjects.RemoveAll(known => known.EndpointId == endpointId);
            m_settings.FederatedSubjects.Add(new FederatedSubject { EndpointId = endpointId, Subject = subject, SeenOn = seenOn });
            SettingsManager.Instance.Save(GetType(), m_settings, ConnectionDetail.ConnectionId.Value.ToString());
        }
    }
}
