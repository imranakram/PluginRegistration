using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xrm.Sdk.PluginRegistration.Wrappers;

namespace Xrm.Sdk.PluginRegistration.Tests.ServiceEndpoints
{
    /// <summary>
    /// The TypeName column of the steps grid (#196): steps on service endpoints and webhooks have no
    /// loaded plug-in type, because Dataverse runs them through its built-in Service Bus plug-in.
    /// </summary>
    [TestFixture]
    public class StepTypeNameTests
    {
        private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.NonPublic;

        private static readonly Guid PluginId = Guid.NewGuid();
        private static readonly Guid QueueId = Guid.NewGuid();
        private static readonly Guid HookId = Guid.NewGuid();

        [Test]
        public void APluginStepShowsItsType()
        {
            Assert.That(TypeName(new CrmPluginStep(Organization()) { PluginId = PluginId }), Is.EqualTo("Contoso.Plugins.OrderPlugin"));
        }

        [Test]
        public void AServiceEndpointStepShowsTheEndpoint()
        {
            // Dataverse points the step at its own Service Bus plug-in type, which isn't loaded
            var step = new CrmPluginStep(Organization()) { PluginId = Guid.NewGuid(), ServiceBusConfigurationId = QueueId };
            Assert.That(TypeName(step), Is.EqualTo("(ServiceEndpoint) Orders queue"));
        }

        [Test]
        public void AWebhookStepShowsTheWebhook()
        {
            var step = new CrmPluginStep(Organization()) { PluginId = Guid.NewGuid(), ServiceBusConfigurationId = HookId };
            Assert.That(TypeName(step), Is.EqualTo("(Webhook) Order hook"));
        }

        [Test]
        public void AnEndpointThatIsNotLoadedShowsItsId()
        {
            var unknown = Guid.NewGuid();
            var step = new CrmPluginStep(Organization()) { PluginId = Guid.NewGuid(), ServiceBusConfigurationId = unknown };
            Assert.That(TypeName(step), Is.EqualTo("(ServiceEndpoint) " + unknown));
        }

        [Test]
        public void APluginStepWhoseTypeIsMissingStillSaysSo()
        {
            var step = new CrmPluginStep(Organization()) { PluginId = Guid.NewGuid() };
            Assert.That(TypeName(step), Is.EqualTo("Error - Unable to retrieve the TypeName"));
        }

        private static object TypeName(CrmPluginStep step) => step.Values["TypeName"];

        private static CrmOrganization Organization()
        {
            // The public constructor loads the whole registration tree; these tests need only the lists
            var org = (CrmOrganization)FormatterServices.GetUninitializedObject(typeof(CrmOrganization));
            var type = typeof(CrmOrganization);

            var plugin = new CrmPlugin(org) { PluginId = PluginId, TypeName = "Contoso.Plugins.OrderPlugin" };
            type.GetField("m_pluginList", InstanceFlags).SetValue(org, new Dictionary<Guid, CrmPlugin> { [PluginId] = plugin });

            var queue = new CrmServiceEndpoint(org) { ServiceEndpointId = QueueId, Name = "Orders queue" };
            type.GetField("m_serviceEndpointList", InstanceFlags).SetValue(org, new Dictionary<Guid, CrmServiceEndpoint> { [QueueId] = queue });

            var hook = new CrmServiceEndpoint(org) { ServiceEndpointId = HookId, Name = "Order hook" };
            type.GetField("m_webhookList", InstanceFlags).SetValue(org, new Dictionary<Guid, CrmServiceEndpoint> { [HookId] = hook });

            type.GetField("m_stepList", InstanceFlags).SetValue(org, new Dictionary<Guid, CrmPluginStep>());
            type.GetField("m_userList", InstanceFlags).SetValue(org, new Dictionary<Guid, CrmUser>());
            return org;
        }
    }
}
