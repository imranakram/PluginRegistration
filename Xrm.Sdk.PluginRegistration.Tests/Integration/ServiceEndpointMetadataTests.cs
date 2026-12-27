namespace Xrm.Sdk.PluginRegistration.Tests.Integration
{
    using Microsoft.Xrm.Sdk;
    using Microsoft.Xrm.Sdk.Messages;
    using Microsoft.Xrm.Sdk.Metadata;
    using NUnit.Framework;
    using System;
    using System.Linq;
    using System.ServiceModel;
    using Xrm.Sdk.PluginRegistration.Wrappers;

    /// <summary>
    /// Checks the serviceendpoint values the tool sends against a real environment: the enums
    /// against the option sets, and each endpoint type the form offers against Create.
    /// </summary>
    [TestFixture]
    [Category(TestBench.Category)]
    internal class ServiceEndpointMetadataTests
    {
        private TestBench bench;
        private CrmOrganization org;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            bench = TestBench.LoadOrIgnore();
            org = bench.LoadOrganization();
        }

        [TestCase("contract", typeof(CrmServiceEndpointContract))]
        [TestCase("authtype", typeof(CrmServiceEndpointAuthType))]
        [TestCase("messageformat", typeof(CrmServiceEndpointMessageFormat))]
        [TestCase("userclaim", typeof(CrmServiceEndpointUserClaim))]
        [TestCase("connectionmode", typeof(CrmServiceEndpointConnectionMode))]
        public void EveryEnumValueIsAnOption(string attribute, Type enumType)
        {
            var response = (RetrieveAttributeResponse)bench.Service.Execute(new RetrieveAttributeRequest
            {
                EntityLogicalName = "serviceendpoint",
                LogicalName = attribute,
            });
            var options = ((EnumAttributeMetadata)response.AttributeMetadata).OptionSet.Options
                .ToDictionary(o => o.Value.Value, o => o.Label?.UserLocalizedLabel?.Label);

            foreach (var value in Enum.GetValues(enumType))
            {
                Assert.That(options.ContainsKey((int)value), Is.True, $"{attribute} has no option {(int)value} for {value}");
            }

            // Labels are localized, so they're only logged, to help when a value is wrong
            TestContext.Progress.WriteLine($"{attribute}: " + string.Join(", ", options.OrderBy(o => o.Key).Select(o => $"{o.Key}={o.Value}")));
        }

        /// <summary>
        /// Every type ServiceEndpointRegistrationForm offers can be created as the form builds it.
        /// Dataverse doesn't contact the namespace or topic when saving, so the addresses are fake.
        /// </summary>
        [TestCase(CrmServiceEndpointContract.OneWay)]
        [TestCase(CrmServiceEndpointContract.Rest)]
        [TestCase(CrmServiceEndpointContract.TwoWay)]
        [TestCase(CrmServiceEndpointContract.Topic)]
        [TestCase(CrmServiceEndpointContract.PersistentQueue)]
        [TestCase(CrmServiceEndpointContract.EventHub)]
        [TestCase(CrmServiceEndpointContract.EventGrid)]
        public void EveryOfferedTypeCanBeCreated(CrmServiceEndpointContract contract)
        {
            var id = bench.Service.Create(NewEndpoint(contract));
            bench.Service.Delete("serviceendpoint", id);
        }

        /// <summary>
        /// Why the form offers "Queue" as the persistent queue contract.
        /// </summary>
        [Test]
        public void TheOldQueueContractIsRejected()
        {
            var fault = Assert.Throws<FaultException<OrganizationServiceFault>>(() =>
            {
                var id = bench.Service.Create(NewEndpoint(CrmServiceEndpointContract.Queue));
                bench.Service.Delete("serviceendpoint", id);
            });
            Assert.That(fault.Message, Does.Contain("PersistentQueue"));
        }

        /// <summary>
        /// Dataverse accepts authtype 9 (managed identity) with a managedidentity lookup. The form
        /// offers it only for the contracts in ServiceEndpointRegistrationForm.ManagedIdentityContracts,
        /// because only those have been seen to post; this only checks that Create takes it.
        /// </summary>
        [TestCase(CrmServiceEndpointContract.PersistentQueue)]
        [TestCase(CrmServiceEndpointContract.Topic)]
        [TestCase(CrmServiceEndpointContract.EventHub)]
        public void AManagedIdentityEndpointCanBeCreated(CrmServiceEndpointContract contract)
        {
            RequireManagedIdentities();
            var identityId = CreateIdentity();
            try
            {
                var id = bench.Service.Create(NewIdentityEndpoint(contract, identityId));
                bench.Service.Delete("serviceendpoint", id);
            }
            finally
            {
                bench.Service.Delete("managedidentity", identityId);
            }
        }

        /// <summary>
        /// Create with a managed identity, read it back, move to SAS and back, then delete the identity.
        /// No Azure resources are needed: Dataverse doesn't contact the namespace when saving.
        /// </summary>
        [Test]
        public void AManagedIdentityQueueRoundTrips()
        {
            RequireManagedIdentities();
            var identityId = CreateIdentity();
            var identityDeleted = false;
            var endpointId = Guid.Empty;
            try
            {
                endpointId = bench.Service.Create(NewIdentityEndpoint(CrmServiceEndpointContract.PersistentQueue, identityId));

                var endpoint = new CrmServiceEndpoint(org) { ServiceEndpointId = endpointId };
                PluginRegistration.Helpers.OrganizationHelper.RefreshServiceEndpoint(org, endpoint);
                Assert.That(endpoint.AuthType, Is.EqualTo(CrmServiceEndpointAuthType.ManagedIdentity));
                Assert.That(endpoint.ManagedIdentityId, Is.EqualTo(identityId));
                Assert.That(endpoint.ManagedIdentityName, Is.EqualTo("PRT-IT endpoint identity"));

                // To SAS: the form asks for a key and unlinks the identity
                endpoint.AuthType = CrmServiceEndpointAuthType.SASKey;
                endpoint.SasKeyName = "RootManageSharedAccessKey";
                endpoint.SasKey = TestKey;
                endpoint.UnlinkManagedIdentity = true;
                PluginRegistration.Helpers.RegistrationHelper.UpdateServiceEndpoint(org, endpoint);
                Assert.That(endpoint.AuthType, Is.EqualTo(CrmServiceEndpointAuthType.SASKey));
                Assert.That(endpoint.ManagedIdentityId, Is.Null);
                Assert.That(endpoint.SasKeyName, Is.EqualTo("RootManageSharedAccessKey"));

                // And back: the SAS key name is cleared
                endpoint.AuthType = CrmServiceEndpointAuthType.ManagedIdentity;
                endpoint.UnlinkManagedIdentity = false;
                endpoint.SasKey = null;
                endpoint.SetManagedIdentity(identityId, null);
                PluginRegistration.Helpers.RegistrationHelper.UpdateServiceEndpoint(org, endpoint);
                Assert.That(endpoint.AuthType, Is.EqualTo(CrmServiceEndpointAuthType.ManagedIdentity));
                Assert.That(endpoint.ManagedIdentityId, Is.EqualTo(identityId));
                Assert.That(endpoint.SasKeyName, Is.Null.Or.Empty);

                // Dataverse doesn't block deleting an identity in use: it unlinks the endpoint
                Assert.That(PluginRegistration.Helpers.ManagedIdentityHelper.FindUsages(bench.Service, identityId),
                    Is.EqualTo(new[] { "service endpoint 'PRT-IT managed identity " + CrmServiceEndpointContract.PersistentQueue + "'" }));
                bench.Service.Delete("managedidentity", identityId);
                identityDeleted = true;
                PluginRegistration.Helpers.OrganizationHelper.RefreshServiceEndpoint(org, endpoint);
                Assert.That(endpoint.AuthType, Is.EqualTo(CrmServiceEndpointAuthType.ManagedIdentity));
                Assert.That(endpoint.ManagedIdentityId, Is.Null);
            }
            finally
            {
                if (endpointId != Guid.Empty)
                {
                    bench.Service.Delete("serviceendpoint", endpointId);
                }

                if (!identityDeleted)
                {
                    bench.Service.Delete("managedidentity", identityId);
                }
            }
        }

        private const string TestKey = "cHJ0LWludGVncmF0aW9uLXRlc3Qta2V5LW5vdC1yZWFsLTEyMzQ1Njc4OTA=";

        private void RequireManagedIdentities()
        {
            if (!org.ManagedIdentitySupported)
            {
                Assert.Ignore("The test bench has no managedidentity table (on-premises or an older online version).");
            }
        }

        private Guid CreateIdentity()
        {
            return PluginRegistration.Helpers.ManagedIdentityHelper.Create(bench.Service, new PluginRegistration.Models.ManagedIdentity
            {
                Name = "PRT-IT endpoint identity",
                ApplicationId = Guid.NewGuid(),
                TenantId = Guid.NewGuid(),
            }, null);
        }

        private static PluginRegistration.Entities.ServiceEndpoint NewIdentityEndpoint(CrmServiceEndpointContract contract, Guid identityId)
        {
            var endpoint = new CrmServiceEndpoint(null)
            {
                Name = "PRT-IT managed identity " + contract,
                Contract = contract,
                ConnectionMode = CrmServiceEndpointConnectionMode.Normal,
                UserClaim = CrmServiceEndpointUserClaim.None,
                AuthType = CrmServiceEndpointAuthType.ManagedIdentity,
                NamespaceAddress = "sb://prt-integration-test.servicebus.windows.net/",
                Path = "probe",
                MessageFormat = CrmServiceEndpointMessageFormat.Json,
            };
            endpoint.SetManagedIdentity(identityId, null);
            return (PluginRegistration.Entities.ServiceEndpoint)endpoint.GenerateCrmEntities()["serviceendpoint"];
        }

        private static PluginRegistration.Entities.ServiceEndpoint NewEndpoint(CrmServiceEndpointContract contract)
        {
            var usesNamespace = CrmServiceEndpoint.IsNamespaceContract(contract);
            var endpoint = new CrmServiceEndpoint(null)
            {
                Name = "PRT-IT type check " + contract,
                Contract = contract,
                ConnectionMode = CrmServiceEndpointConnectionMode.Normal,
                UserClaim = CrmServiceEndpointUserClaim.None,
                AuthType = usesNamespace ? CrmServiceEndpointAuthType.SASKey : CrmServiceEndpointAuthType.AccessKey,
                NamespaceAddress = usesNamespace ? "sb://prt-integration-test.servicebus.windows.net/" : null,
                Path = usesNamespace ? "probe" : null,
                SasKeyName = usesNamespace ? "RootManageSharedAccessKey" : null,
                SasKey = usesNamespace ? "cHJ0LWludGVncmF0aW9uLXRlc3Qta2V5LW5vdC1yZWFsLTEyMzQ1Njc4OTA=" : null,
                MessageFormat = usesNamespace ? CrmServiceEndpointMessageFormat.Json : (CrmServiceEndpointMessageFormat?)null,
                Url = usesNamespace ? null : "https://prt-integration-test.westeurope-1.eventgrid.azure.net/api/events",
                AuthValue = usesNamespace ? null : "cHJ0LWludGVncmF0aW9uLXRlc3Qta2V5LW5vdC1yZWFsLTEyMzQ1Njc4OTA=",
            };
            return (PluginRegistration.Entities.ServiceEndpoint)endpoint.GenerateCrmEntities()["serviceendpoint"];
        }
    }
}
