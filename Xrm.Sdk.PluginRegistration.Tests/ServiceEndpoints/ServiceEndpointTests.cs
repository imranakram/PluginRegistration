using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Xrm.Sdk;
using Label = System.Windows.Forms.Label;
using Xrm.Sdk.PluginRegistration.Entities;
using Xrm.Sdk.PluginRegistration.Forms;
using Xrm.Sdk.PluginRegistration.Wrappers;

namespace Xrm.Sdk.PluginRegistration.Tests.ServiceEndpoints
{
    /// <summary>
    /// Registering and editing Azure service endpoints (Service Bus, relays, Event Hub, Event Grid).
    /// </summary>
    [TestFixture]
    public class ServiceEndpointTests
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string Namespace = "sb://contoso.servicebus.windows.net/";

        [Test]
        public void TheEnumsUseTheDataverseOptionValues()
        {
            // serviceendpoint option sets, as listed in the Dataverse table reference
            Assert.That((int)CrmServiceEndpointContract.OneWay, Is.EqualTo(1));
            Assert.That((int)CrmServiceEndpointContract.Queue, Is.EqualTo(2));
            Assert.That((int)CrmServiceEndpointContract.Rest, Is.EqualTo(3));
            Assert.That((int)CrmServiceEndpointContract.TwoWay, Is.EqualTo(4));
            Assert.That((int)CrmServiceEndpointContract.Topic, Is.EqualTo(5));
            Assert.That((int)CrmServiceEndpointContract.PersistentQueue, Is.EqualTo(6));
            Assert.That((int)CrmServiceEndpointContract.EventHub, Is.EqualTo(7));
            Assert.That((int)CrmServiceEndpointContract.Webhook, Is.EqualTo(8));
            Assert.That((int)CrmServiceEndpointContract.EventGrid, Is.EqualTo(9));

            Assert.That((int)CrmServiceEndpointAuthType.SASKey, Is.EqualTo(2));
            Assert.That((int)CrmServiceEndpointAuthType.SASToken, Is.EqualTo(3));
            Assert.That((int)CrmServiceEndpointAuthType.WebhookKey, Is.EqualTo(4));
            Assert.That((int)CrmServiceEndpointAuthType.HttpHeader, Is.EqualTo(5));
            Assert.That((int)CrmServiceEndpointAuthType.HttpQueryString, Is.EqualTo(6));
            Assert.That((int)CrmServiceEndpointAuthType.AccessKey, Is.EqualTo(8));
            Assert.That((int)CrmServiceEndpointAuthType.ManagedIdentity, Is.EqualTo(9));

            Assert.That((int)CrmServiceEndpointMessageFormat.BinaryXml, Is.EqualTo(1));
            Assert.That((int)CrmServiceEndpointMessageFormat.Json, Is.EqualTo(2));
            Assert.That((int)CrmServiceEndpointMessageFormat.TextXml, Is.EqualTo(3));

            Assert.That((int)CrmServiceEndpointUserClaim.None, Is.EqualTo(1));
            Assert.That((int)CrmServiceEndpointUserClaim.UserId, Is.EqualTo(2));
            Assert.That((int)CrmServiceEndpointUserClaim.UserInfo, Is.EqualTo(3));
        }

        [Test]
        public void ANamespaceEndpointSendsItsAddressAndOnlyTheSecretsThatWereEntered()
        {
            var endpoint = new CrmServiceEndpoint(null)
            {
                Contract = CrmServiceEndpointContract.Queue,
                NamespaceAddress = Namespace,
                Path = "orders",
                AuthType = CrmServiceEndpointAuthType.SASKey,
                SasKeyName = "send",
                MessageFormat = CrmServiceEndpointMessageFormat.Json,
            };

            var kept = Entity(endpoint);
            Assert.That(kept.NamespaceAddress, Is.EqualTo(Namespace));
            Assert.That(kept.NamespaceFormat.Value, Is.EqualTo(2), "Namespace Address");
            Assert.That(kept.SASKeyName, Is.EqualTo("send"));
            Assert.That(kept.MessageFormat.Value, Is.EqualTo(2));
            Assert.That(kept.Attributes.ContainsKey("saskey"), Is.False, "Not sent, so Dataverse keeps it");
            Assert.That(kept.Attributes.ContainsKey("sastoken"), Is.False);
            Assert.That(kept.Attributes.ContainsKey("authvalue"), Is.False);

            endpoint.SasKey = "key";
            Assert.That(Entity(endpoint).SASKey, Is.EqualTo("key"));
        }

        [Test]
        public void AUrlEndpointSendsNoNamespaceFields()
        {
            var endpoint = new CrmServiceEndpoint(null)
            {
                Contract = CrmServiceEndpointContract.EventGrid,
                Url = "https://topic.westeurope-1.eventgrid.azure.net/api/events",
                AuthType = CrmServiceEndpointAuthType.AccessKey,
                AuthValue = "key",
                NamespaceAddress = Namespace,
                SasKey = "ignored",
            };

            var entity = Entity(endpoint);
            Assert.That(entity.AuthValue, Is.EqualTo("key"));
            Assert.That(entity.Attributes.ContainsKey("namespaceaddress"), Is.False);
            Assert.That(entity.Attributes.ContainsKey("namespaceformat"), Is.False);
            Assert.That(entity.Attributes.ContainsKey("saskey"), Is.False);
        }

        [TestCase("contoso.servicebus.windows.net", Namespace)]
        [TestCase("  contoso.servicebus.windows.net/ ", Namespace)]
        [TestCase("sb://contoso.servicebus.windows.net", Namespace)]
        [TestCase("sb://contoso.servicebus.windows.net/", Namespace)]
        [TestCase("https://contoso.servicebus.windows.net:443/", Namespace)]
        [TestCase("", "")]
        public void TheNamespaceAddressIsCompletedToTheSbForm(string entered, string saved)
        {
            Assert.That(ServiceEndpointRegistrationForm.NormalizeNamespaceAddress(entered), Is.EqualTo(saved));
        }

        [Test]
        public void WebhooksAndServiceEndpointsHaveTheirOwnIcons()
        {
            var webhook = new CrmServiceEndpoint(null) { Contract = CrmServiceEndpointContract.Webhook };
            var queue = new CrmServiceEndpoint(null) { Contract = CrmServiceEndpointContract.PersistentQueue };

            Assert.That(webhook.NodeImageType, Is.EqualTo(Controls.CrmTreeNodeImageType.WebHook));
            Assert.That(queue.NodeImageType, Is.EqualTo(Controls.CrmTreeNodeImageType.ServiceEndpoint));

            var images = CrmResources.LoadImage(Controls.CrmTreeNodeImageType.WebHook, Controls.CrmTreeNodeImageType.ServiceEndpoint);
            Assert.That(images[Controls.CrmTreeNodeImageType.WebHook], Is.Not.Null);
            Assert.That(images[Controls.CrmTreeNodeImageType.ServiceEndpoint], Is.Not.Null);
        }

        [Test]
        public void ThePropertyGridShowsOnlyTheAddressFieldsOfTheEndpointsType()
        {
            var queue = new CrmServiceEndpoint(null)
            {
                Contract = CrmServiceEndpointContract.PersistentQueue,
                NamespaceAddress = Namespace,
                Path = "orders",
                SasKeyName = "send",
                SolutionNamespace = " ",
                MessageFormat = CrmServiceEndpointMessageFormat.Json,
            };
            Assert.That(GridProperties(queue), Does.Contain("NamespaceAddress").And.Contain("Path").And.Contain("SasKeyName").And.Contain("MessageFormat"));
            Assert.That(GridProperties(queue), Does.Not.Contain("Url").And.Not.Contain("SolutionNamespace"));

            var webhook = new CrmServiceEndpoint(null)
            {
                Contract = CrmServiceEndpointContract.Webhook,
                Url = "https://example.invalid/hook",
                Path = " ",
                MessageFormat = CrmServiceEndpointMessageFormat.Json,
            };
            Assert.That(GridProperties(webhook), Does.Contain("Url"));
            Assert.That(GridProperties(webhook), Does.Not.Contain("NamespaceAddress").And.Not.Contain("Path").And.Not.Contain("MessageFormat"));
        }

        [TestCase(CrmServiceEndpointContract.ManagedDataLake, true)]
        [TestCase(CrmServiceEndpointContract.ContainerStorage, true)]
        [TestCase(CrmServiceEndpointContract.PersistentQueue, false)]
        [TestCase(CrmServiceEndpointContract.Queue, false)]
        [TestCase(CrmServiceEndpointContract.EventGrid, false)]
        [TestCase(CrmServiceEndpointContract.Webhook, false)]
        public void EndpointsDataverseManagesItselfAreSystemItems(CrmServiceEndpointContract contract, bool system)
        {
            // System items can't be updated, unregistered or get new steps
            Assert.That(new CrmServiceEndpoint(null) { Contract = contract }.IsSystemCrmEntity, Is.EqualTo(system));
        }

        [Test]
        public void AStepOnAServiceEndpointHasTheEndpointAsItsHandler()
        {
            var endpointId = Guid.NewGuid();
            // As loaded: the endpoint stands in for the assembly, and Dataverse fills in the Service Bus plug-in
            var step = new CrmPluginStep(null)
            {
                AssemblyId = endpointId,
                PluginId = new CrmServiceEndpoint(null).ServiceBusPlugin,
                ServiceBusConfigurationId = endpointId,
            };

            var entity = (SdkMessageProcessingStep)step.GenerateCrmEntities()[SdkMessageProcessingStep.EntityLogicalName];

            Assert.That(entity.EventHandler.LogicalName, Is.EqualTo(ServiceEndpoint.EntityLogicalName));
            Assert.That(entity.EventHandler.Id, Is.EqualTo(endpointId));
        }

        [Test]
        public void TheRelaysAndTheServiceBusEntitiesUseANamespace()
        {
            var namespaced = Enum.GetValues(typeof(CrmServiceEndpointContract)).Cast<CrmServiceEndpointContract>()
                .Where(CrmServiceEndpoint.IsNamespaceContract);
            Assert.That(namespaced, Is.EquivalentTo(new[]
            {
                CrmServiceEndpointContract.OneWay, CrmServiceEndpointContract.Queue, CrmServiceEndpointContract.Rest,
                CrmServiceEndpointContract.TwoWay, CrmServiceEndpointContract.Topic, CrmServiceEndpointContract.PersistentQueue,
                CrmServiceEndpointContract.EventHub,
            }));
        }

        [Test, Apartment(ApartmentState.STA)]
        public void ANewQueueNeedsANamespaceAQueueNameAndAKey()
        {
            using (var form = NewForm(null))
            {
                Assert.That(IsShown(Field<Label>(form, "lblSecretHint")), Is.False);
                Assert.That(IsShown(Field<TextBox>(form, "txtNamespace")), Is.True);
                Assert.That(IsShown(Field<TextBox>(form, "txtUrl")), Is.False);

                Field<TextBox>(form, "txtName").Text = "Orders";
                Assert.That(Build(form, out var errors), Is.Null);
                Assert.That(errors, Is.EqualTo(new[]
                {
                    "Namespace address is required.",
                    "Queue name is required.",
                    "SAS key name is required.",
                    "SAS key is required.",
                }));

                Field<TextBox>(form, "txtNamespace").Text = "contoso";
                Field<TextBox>(form, "txtPath").Text = " orders ";
                Field<TextBox>(form, "txtSasKeyName").Text = "send";
                Field<TextBox>(form, "txtSasKey").Text = " key ";
                Build(form, out errors);
                Assert.That(errors, Is.EqualTo(new[] { "Namespace address must be the namespace's host name, such as contoso.servicebus.windows.net." }));

                // The plain host name is enough: the sb:// form Dataverse wants is filled in
                Field<TextBox>(form, "txtNamespace").Text = "contoso.servicebus.windows.net";
                var endpoint = Build(form, out errors);
                Assert.That(errors, Is.Empty);
                Assert.That(endpoint.NamespaceAddress, Is.EqualTo(Namespace));
                Assert.That(endpoint.ServiceEndpointId, Is.EqualTo(Guid.Empty));
                Assert.That(endpoint.Contract, Is.EqualTo(CrmServiceEndpointContract.PersistentQueue), "Dataverse rejects the old Queue contract");
                Assert.That(endpoint.Path, Is.EqualTo("orders"));
                Assert.That(endpoint.AuthType, Is.EqualTo(CrmServiceEndpointAuthType.SASKey));
                Assert.That(endpoint.SasKey, Is.EqualTo("key"));
                Assert.That(endpoint.MessageFormat, Is.EqualTo(CrmServiceEndpointMessageFormat.Json));
                Assert.That(endpoint.UserClaim, Is.EqualTo(CrmServiceEndpointUserClaim.None));
                Assert.That(endpoint.ConnectionMode, Is.EqualTo(CrmServiceEndpointConnectionMode.Normal));
            }
        }

        [Test, Apartment(ApartmentState.STA)]
        public void ASasTokenReplacesTheKeyFields()
        {
            using (var form = NewForm(null))
            {
                Choose(form, "cmbContract", "Event Hub");
                Choose(form, "cmbAuth", "SAS token");

                Assert.That(IsShown(Field<TextBox>(form, "txtSasKey")), Is.False);
                Assert.That(IsShown(Field<TextBox>(form, "txtSasToken")), Is.True);

                Field<TextBox>(form, "txtName").Text = "Telemetry";
                Field<TextBox>(form, "txtNamespace").Text = Namespace;
                Build(form, out var errors);
                Assert.That(errors, Is.EqualTo(new[] { "Event Hub name is required.", "SAS token is required." }));

                Field<TextBox>(form, "txtPath").Text = "hub";
                Field<TextBox>(form, "txtSasToken").Text = "SharedAccessSignature sr=x&sig=y";
                var endpoint = Build(form, out errors);
                Assert.That(errors, Is.Empty);
                Assert.That(endpoint.Contract, Is.EqualTo(CrmServiceEndpointContract.EventHub));
                Assert.That(endpoint.AuthType, Is.EqualTo(CrmServiceEndpointAuthType.SASToken));
                Assert.That(endpoint.SasToken, Is.EqualTo("SharedAccessSignature sr=x&sig=y"));
                Assert.That(endpoint.SasKeyName, Is.Null);
            }
        }

        [Test, Apartment(ApartmentState.STA)]
        public void ARelayDefaultsToBinaryXmlAndNeedsNoPath()
        {
            using (var form = NewForm(null))
            {
                Choose(form, "cmbContract", "Two-way relay");
                Assert.That(Field<ComboBox>(form, "cmbMessageFormat").SelectedItem.ToString(), Is.EqualTo("Binary XML"));

                Field<TextBox>(form, "txtName").Text = "Relay";
                Field<TextBox>(form, "txtNamespace").Text = Namespace;
                Field<TextBox>(form, "txtSasKeyName").Text = "listen";
                Field<TextBox>(form, "txtSasKey").Text = "key";
                Assert.That(Build(form, out var errors), Is.Not.Null);
                Assert.That(errors, Is.Empty);
            }
        }

        [Test, Apartment(ApartmentState.STA)]
        public void AnEventGridTopicNeedsAnHttpsUrlAndAnAccessKey()
        {
            using (var form = NewForm(null))
            {
                Choose(form, "cmbContract", "Event Grid");
                Assert.That(IsShown(Field<TextBox>(form, "txtNamespace")), Is.False);
                Assert.That(IsShown(Field<TextBox>(form, "txtUrl")), Is.True);
                Assert.That(IsShown(Field<TextBox>(form, "txtAccessKey")), Is.True);
                Assert.That(Field<ComboBox>(form, "cmbAuth").SelectedItem.ToString(), Is.EqualTo("Access key"));

                Field<TextBox>(form, "txtName").Text = "Grid";
                Field<TextBox>(form, "txtUrl").Text = "http://topic.example.invalid/api/events";
                Build(form, out var errors);
                Assert.That(errors, Is.EqualTo(new[] { "Topic endpoint URL must be a full https:// address.", "Access key is required." }));

                Field<TextBox>(form, "txtUrl").Text = "https://topic.example.invalid/api/events";
                Field<TextBox>(form, "txtAccessKey").Text = "key";
                var endpoint = Build(form, out errors);
                Assert.That(errors, Is.Empty);
                Assert.That(endpoint.Contract, Is.EqualTo(CrmServiceEndpointContract.EventGrid));
                Assert.That(endpoint.AuthType, Is.EqualTo(CrmServiceEndpointAuthType.AccessKey));
                Assert.That(endpoint.AuthValue, Is.EqualTo("key"));
                Assert.That(endpoint.NamespaceAddress, Is.Null);
                Assert.That(endpoint.MessageFormat, Is.Null);
            }
        }

        [Test, Apartment(ApartmentState.STA)]
        public void EditingFillsInTheSavedValuesAndKeepsTheKeyWhenLeftEmpty()
        {
            var existing = SavedTopic();
            using (var form = NewForm(existing))
            {
                Assert.That(Field<TextBox>(form, "txtName").Text, Is.EqualTo("Orders"));
                Assert.That(Field<ComboBox>(form, "cmbContract").SelectedItem.ToString(), Is.EqualTo("Topic"));
                Assert.That(Field<TextBox>(form, "txtNamespace").Text, Is.EqualTo(Namespace));
                Assert.That(Field<TextBox>(form, "txtPath").Text, Is.EqualTo("orders"));
                Assert.That(Field<TextBox>(form, "txtSasKeyName").Text, Is.EqualTo("send"));
                Assert.That(Field<ComboBox>(form, "cmbMessageFormat").SelectedItem.ToString(), Is.EqualTo("Text XML"));
                Assert.That(Field<ComboBox>(form, "cmbUserClaim").SelectedItem.ToString(), Is.EqualTo("User info"));
                Assert.That(Field<Label>(form, "lblSecretHint").Text, Does.Contain("Leave empty to keep them"));

                Field<TextBox>(form, "txtPath").Text = "orders-v2";
                var endpoint = Build(form, out var errors);
                Assert.That(errors, Is.Empty);
                Assert.That(endpoint.ServiceEndpointId, Is.EqualTo(existing.ServiceEndpointId));
                Assert.That(endpoint.Path, Is.EqualTo("orders-v2"));
                Assert.That(endpoint.SasKey, Is.Null, "Empty keeps the saved key");
                Assert.That(endpoint.MessageFormat, Is.EqualTo(CrmServiceEndpointMessageFormat.TextXml));
                Assert.That(Entity(endpoint).Attributes.ContainsKey("saskey"), Is.False);

                // Moving to another Service Bus entity keeps the key as well
                Choose(form, "cmbContract", "Queue");
                Assert.That(Build(form, out errors).SasKey, Is.Null);
                Assert.That(errors, Is.Empty);
            }
        }

        [Test, Apartment(ApartmentState.STA)]
        public void ChangingTheAuthenticationTypeNeedsTheNewSecret()
        {
            using (var form = NewForm(SavedTopic()))
            {
                Choose(form, "cmbAuth", "SAS token");
                Assert.That(Field<Label>(form, "lblSecretHint").Text, Is.EqualTo("Enter the key for the new authentication type."));
                Assert.That(Build(form, out var errors), Is.Null);
                Assert.That(errors, Is.EqualTo(new[] { "SAS token is required." }));
            }
        }

        [Test, Apartment(ApartmentState.STA)]
        public void AnEndpointWithAnAuthenticationTheDialogDoesntOfferCanStillBeOpened()
        {
            // For example an old ACS endpoint (authtype 1): the dialog falls back to SAS key and asks for one
            var existing = SavedTopic();
            existing.AuthType = (CrmServiceEndpointAuthType)1;
            using (var form = NewForm(existing))
            {
                Assert.That(Field<ComboBox>(form, "cmbAuth").SelectedItem.ToString(), Is.EqualTo("SAS key"));
                Build(form, out var errors);
                Assert.That(errors, Is.EqualTo(new[] { "SAS key is required." }));
            }
        }

        [Test, Apartment(ApartmentState.STA)]
        public void AnEndpointOnTheOldQueueContractIsSavedAsAPersistentQueue()
        {
            var existing = SavedTopic();
            existing.Contract = CrmServiceEndpointContract.Queue;
            using (var form = NewForm(existing))
            {
                Assert.That(Field<ComboBox>(form, "cmbContract").SelectedItem.ToString(), Is.EqualTo("Queue"));
                var endpoint = Build(form, out var errors);
                Assert.That(errors, Is.Empty);
                Assert.That(endpoint.Contract, Is.EqualTo(CrmServiceEndpointContract.PersistentQueue));
                Assert.That(endpoint.SasKey, Is.Null, "Still a namespace endpoint with the same authentication, so the key is kept");
            }
        }

        [Test]
        public void AManagedIdentityEndpointSendsTheLookupAndClearsTheSasFields()
        {
            var identityId = Guid.NewGuid();
            var endpoint = new CrmServiceEndpoint(null)
            {
                Contract = CrmServiceEndpointContract.PersistentQueue,
                NamespaceAddress = Namespace,
                Path = "orders",
                AuthType = CrmServiceEndpointAuthType.ManagedIdentity,
                SasKeyName = "left over",
                MessageFormat = CrmServiceEndpointMessageFormat.Json,
            };
            endpoint.SetManagedIdentity(identityId, "Orders Identity");

            var entity = Entity(endpoint);
            Assert.That(entity.AuthType.Value, Is.EqualTo(9));
            Assert.That(entity.NamespaceAddress, Is.EqualTo(Namespace));
            Assert.That(entity.NamespaceFormat.Value, Is.EqualTo(2));
            Assert.That(entity.GetAttributeValue<EntityReference>("managedidentityid").Id, Is.EqualTo(identityId));
            Assert.That(entity.GetAttributeValue<EntityReference>("managedidentityid").LogicalName, Is.EqualTo("managedidentity"));
            foreach (var secret in new[] { "saskeyname", "saskey", "sastoken" })
            {
                Assert.That(entity.Attributes.ContainsKey(secret), Is.True, $"{secret} is sent, to clear a SAS endpoint's value");
                Assert.That(entity[secret], Is.Null, secret);
            }
        }

        [Test]
        public void TheIdentityLookupIsOnlySentToUnlinkWhenAskedTo()
        {
            var endpoint = SavedTopic();
            Assert.That(Entity(endpoint).Attributes.ContainsKey("managedidentityid"), Is.False,
                "On-premises organizations don't have the column, so it isn't sent by default");

            endpoint.UnlinkManagedIdentity = true;
            var entity = Entity(endpoint);
            Assert.That(entity.Attributes.ContainsKey("managedidentityid"), Is.True);
            Assert.That(entity["managedidentityid"], Is.Null);
        }

        [Test]
        public void TheIdentityIsReadOnlyWhenTheOrganizationHasManagedIdentities()
        {
            var identityId = Guid.NewGuid();
            var entity = new ServiceEndpoint { ServiceEndpointId = Guid.NewGuid(), AuthType = new OptionSetValue(9) };
            entity["managedidentityid"] = new EntityReference("managedidentity", identityId) { Name = "Orders Identity" };

            var online = new CrmServiceEndpoint(Organization(supported: true), entity);
            Assert.That(online.AuthType, Is.EqualTo(CrmServiceEndpointAuthType.ManagedIdentity));
            Assert.That(online.ManagedIdentityId, Is.EqualTo(identityId));
            Assert.That(online.ManagedIdentityName, Is.EqualTo("Orders Identity"));

            var unsupported = new CrmServiceEndpoint(Organization(supported: false), entity);
            Assert.That(unsupported.ManagedIdentityId, Is.Null);
        }

        [Test]
        public void ThePropertyGridShowsTheIdentityOnlyForManagedIdentityEndpoints()
        {
            var queue = SavedTopic();
            Assert.That(GridProperties(queue), Does.Not.Contain("ManagedIdentityName").And.Not.Contain("ManagedIdentityId"));

            queue.AuthType = CrmServiceEndpointAuthType.ManagedIdentity;
            Assert.That(GridProperties(queue), Does.Contain("ManagedIdentityName").And.Contain("ManagedIdentityId"));
            Assert.That(queue.ManagedIdentityName, Is.EqualTo(CrmServiceEndpoint.MissingManagedIdentityText));

            queue.SetManagedIdentity(Guid.NewGuid(), "Orders Identity");
            Assert.That(queue.ManagedIdentityName, Is.EqualTo("Orders Identity"));
        }

        [TestCase(CrmServiceEndpointAuthType.ManagedIdentity, false, CrmServiceEndpoint.MissingManagedIdentityText)]
        [TestCase(CrmServiceEndpointAuthType.ManagedIdentity, true, "Orders Identity")]
        [TestCase(CrmServiceEndpointAuthType.SASKey, false, CrmServiceEndpoint.NotUsedManagedIdentityText)]
        [TestCase(CrmServiceEndpointAuthType.SASToken, false, CrmServiceEndpoint.NotUsedManagedIdentityText)]
        public void OnlyAManagedIdentityEndpointWithoutOneSaysItWasDeleted(CrmServiceEndpointAuthType authType, bool linked, string expected)
        {
            // An endpoint switched to SAS, or one that never had an identity, isn't broken
            var endpoint = new CrmServiceEndpoint(null) { AuthType = authType };
            if (linked)
            {
                endpoint.SetManagedIdentity(Guid.NewGuid(), "Orders Identity");
            }

            Assert.That(endpoint.ManagedIdentityName, Is.EqualTo(expected));
        }

        [Test, Apartment(ApartmentState.STA)]
        public void ManagedIdentityIsOfferedOnlineForQueues()
        {
            using (var form = NewForm(null))
            {
                Assert.That(AuthChoices(form), Is.EqualTo(new[] { "SAS key", "SAS token" }), "Not offered without managed identity support");
            }

            using (var form = NewForm(null, Organization(supported: true)))
            {
                Assert.That(AuthChoices(form), Is.EqualTo(new[] { "SAS key", "SAS token", "Managed identity" }));

                Choose(form, "cmbContract", "Topic");
                Assert.That(AuthChoices(form), Does.Not.Contain("Managed identity"), "Only queues have been seen to post with one");

                Choose(form, "cmbContract", "Event Grid");
                Assert.That(AuthChoices(form), Is.EqualTo(new[] { "Access key" }));
            }
        }

        [Test, Apartment(ApartmentState.STA)]
        public void AManagedIdentityQueueNeedsAnIdentityAndNoKey()
        {
            using (var form = NewForm(null, Organization(supported: true)))
            {
                Field<TextBox>(form, "txtName").Text = "Orders";
                Field<TextBox>(form, "txtNamespace").Text = "contoso.servicebus.windows.net";
                Field<TextBox>(form, "txtPath").Text = "orders";
                Choose(form, "cmbAuth", "Managed identity");

                Assert.That(IsShown(Field<Panel>(form, "pnlManagedIdentity")), Is.True);
                Assert.That(IsShown(Field<Label>(form, "lblManagedIdentityHint")), Is.True);
                Assert.That(IsShown(Field<TextBox>(form, "txtSasKeyName")), Is.False);
                Assert.That(IsShown(Field<TextBox>(form, "txtSasKey")), Is.False);
                Assert.That(IsShown(Field<TextBox>(form, "txtSasToken")), Is.False);

                Assert.That(Build(form, out var errors), Is.Null);
                Assert.That(errors, Is.EqualTo(new[] { "A managed identity is required." }));

                var identityId = Guid.NewGuid();
                SetIdentity(form, identityId, "Orders Identity");
                Assert.That(Field<TextBox>(form, "txtManagedIdentity").Text, Is.EqualTo("Orders Identity"));

                var endpoint = Build(form, out errors);
                Assert.That(errors, Is.Empty);
                Assert.That(endpoint.AuthType, Is.EqualTo(CrmServiceEndpointAuthType.ManagedIdentity));
                Assert.That(endpoint.ManagedIdentityId, Is.EqualTo(identityId));
                Assert.That(endpoint.SasKey, Is.Null);
                Assert.That(endpoint.UnlinkManagedIdentity, Is.False);
                Assert.That(Entity(endpoint).GetAttributeValue<EntityReference>("managedidentityid").Id, Is.EqualTo(identityId));
            }
        }

        [Test, Apartment(ApartmentState.STA)]
        public void MovingAnEndpointFromAManagedIdentityToSasNeedsAKeyAndUnlinksTheIdentity()
        {
            var identityId = Guid.NewGuid();
            var existing = SavedTopic();
            existing.Contract = CrmServiceEndpointContract.PersistentQueue;
            existing.AuthType = CrmServiceEndpointAuthType.ManagedIdentity;
            existing.SasKeyName = null;
            existing.SetManagedIdentity(identityId, "Orders Identity");

            using (var form = NewForm(existing, Organization(supported: true)))
            {
                Assert.That(Field<ComboBox>(form, "cmbAuth").SelectedItem.ToString(), Is.EqualTo("Managed identity"));
                Assert.That(Field<TextBox>(form, "txtManagedIdentity").Text, Is.EqualTo("Orders Identity"));
                Assert.That(IsShown(Field<Label>(form, "lblSecretHint")), Is.False, "There is no key to keep");
                var kept = Build(form, out var errors);
                Assert.That(errors, Is.Empty);
                Assert.That(kept.ManagedIdentityId, Is.EqualTo(identityId));

                Choose(form, "cmbAuth", "SAS key");
                Assert.That(IsShown(Field<Panel>(form, "pnlManagedIdentity")), Is.False);
                Build(form, out errors);
                Assert.That(errors, Is.EqualTo(new[] { "SAS key name is required.", "SAS key is required." }));

                Field<TextBox>(form, "txtSasKeyName").Text = "send";
                Field<TextBox>(form, "txtSasKey").Text = "key";
                var moved = Build(form, out errors);
                Assert.That(errors, Is.Empty);
                Assert.That(moved.UnlinkManagedIdentity, Is.True);
                var entity = Entity(moved);
                Assert.That(entity.AuthType.Value, Is.EqualTo(2));
                Assert.That(entity.Attributes.ContainsKey("managedidentityid"), Is.True);
                Assert.That(entity["managedidentityid"], Is.Null);
                Assert.That(entity.SASKey, Is.EqualTo("key"));
            }
        }

        [TestCase("Create", true)]
        [TestCase("create", true)]
        [TestCase("Update", false)]
        [TestCase("Delete", false)]
        public void OnCreateThePostImageIsTheOnlyChoice(string message, bool onlyPost)
        {
            Assert.That(ImageRegistrationForm.OnlyPostImageAllowed(message), Is.EqualTo(onlyPost));
        }

        private static CrmServiceEndpoint SavedTopic() => new CrmServiceEndpoint(null)
        {
            ServiceEndpointId = Guid.NewGuid(),
            Name = "Orders",
            Contract = CrmServiceEndpointContract.Topic,
            NamespaceAddress = Namespace,
            Path = "orders",
            AuthType = CrmServiceEndpointAuthType.SASKey,
            SasKeyName = "send",
            MessageFormat = CrmServiceEndpointMessageFormat.TextXml,
            UserClaim = CrmServiceEndpointUserClaim.UserInfo,
        };

        private static string[] GridProperties(CrmServiceEndpoint endpoint) =>
            TypeDescriptor.GetProperties(endpoint, new Attribute[] { BrowsableAttribute.Yes }).Cast<PropertyDescriptor>().Select(p => p.Name).ToArray();

        private static ServiceEndpoint Entity(CrmServiceEndpoint endpoint) =>
            (ServiceEndpoint)endpoint.GenerateCrmEntities()[ServiceEndpoint.EntityLogicalName];

        private static ServiceEndpointRegistrationForm NewForm(CrmServiceEndpoint existing, CrmOrganization org = null) =>
            new ServiceEndpointRegistrationForm(org ?? (CrmOrganization)FormatterServices.GetUninitializedObject(typeof(CrmOrganization)), null, existing);

        private static CrmOrganization Organization(bool supported) =>
            ManagedIdentities.ManagedIdentityTests.Organization(new RecordingOrganizationService(), online: true, supported: supported);

        private static string[] AuthChoices(ServiceEndpointRegistrationForm form) =>
            Field<ComboBox>(form, "cmbAuth").Items.Cast<object>().Select(item => item.ToString()).ToArray();

        private static void SetIdentity(ServiceEndpointRegistrationForm form, Guid id, string name) =>
            typeof(ServiceEndpointRegistrationForm).GetMethod("SetManagedIdentity", Flags).Invoke(form, new object[] { id, name });

        private static CrmServiceEndpoint Build(ServiceEndpointRegistrationForm form, out List<string> errors)
        {
            var args = new object[] { null };
            var endpoint = (CrmServiceEndpoint)typeof(ServiceEndpointRegistrationForm).GetMethod("BuildServiceEndpoint", Flags).Invoke(form, args);
            errors = (List<string>)args[0];
            return endpoint;
        }

        private static void Choose(ServiceEndpointRegistrationForm form, string comboBox, string label)
        {
            var box = Field<ComboBox>(form, comboBox);
            box.SelectedItem = box.Items.Cast<object>().Single(item => item.ToString() == label);
        }

        private static T Field<T>(ServiceEndpointRegistrationForm form, string name) =>
            (T)typeof(ServiceEndpointRegistrationForm).GetField(name, Flags).GetValue(form);

        /// <summary>The control's own Visible setting; Visible reads false while the form isn't shown.</summary>
        private static bool IsShown(Control control) => (bool)typeof(Control).GetMethod("GetState", Flags).Invoke(control, new object[] { 0x2 });
    }
}
