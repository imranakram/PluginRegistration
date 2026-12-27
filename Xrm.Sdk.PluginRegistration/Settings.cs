using System.Collections.Generic;

namespace Xrm.Sdk.PluginRegistration
{
    public class Settings
    {
        #region Public Properties

        public string ExcludedAssemblies { get; set; }
        public bool ExcludeManagedAssemblies { get; set; }

        /// <summary>List managed Custom APIs in Display by Custom API. Off, the default, hides them.</summary>
        public bool ShowManagedCustomApis { get; set; }

        public List<PluginAssemblyFileMapping> Mappings { get; set; } = new List<PluginAssemblyFileMapping>();

        /// <summary>
        /// The last federated credential subject seen for each managed identity service endpoint. Dataverse
        /// clears it from the job once a resent post succeeds, so the tool keeps its own copy.
        /// </summary>
        public List<FederatedSubject> FederatedSubjects { get; set; } = new List<FederatedSubject>();

        #endregion Public Properties
    }

    public class FederatedSubject
    {
        public System.Guid EndpointId { get; set; }

        public string Subject { get; set; }

        public System.DateTime SeenOn { get; set; }
    }
}