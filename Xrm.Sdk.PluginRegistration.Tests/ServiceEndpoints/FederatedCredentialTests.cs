using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using NUnit.Framework;
using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Label = System.Windows.Forms.Label;
using Microsoft.Xrm.Sdk.Messages;
using Xrm.Sdk.PluginRegistration.Forms;
using Xrm.Sdk.PluginRegistration.Helpers;

namespace Xrm.Sdk.PluginRegistration.Tests.ServiceEndpoints
{
    /// <summary>
    /// Reading the federated credential subject of a managed identity service endpoint from its system jobs.
    /// </summary>
    [TestFixture]
    public class FederatedCredentialTests
    {
        private const string Subject = "/eid1/c/pub/t/AbCdEfGhIjKlMnOpQrStUw/a/qzXoWDkuqUa3l6zM5mM0Rw/n/svc-ep/e/11111111-2222-3333-4444-555555555555/h/0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        // As Dataverse reports them on the waiting system job
        private const string MismatchMessage = "AADSTS700213: No matching federated identity record found for presented assertion subject '" + Subject +
            "'. Check your federated identity credential Subject, Audience and Issuer against the presented assertion.";

        private const string NoCredentialMessage = "AADSTS70025: The client '00000000-0000-0000-0000-000000000001'(Orders) has no configured federated identity credentials.";

        [Test]
        public void TheSubjectIsReadFromASubjectMismatch()
        {
            Assert.That(FederatedCredentialHelper.ParseSubject(MismatchMessage), Is.EqualTo(Subject));
            Assert.That(FederatedCredentialHelper.ParseSubject("Trace:" + Environment.NewLine + MismatchMessage + Environment.NewLine + "at ..."), Is.EqualTo(Subject));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase(NoCredentialMessage)]
        [TestCase("Rejected for subject 'something' by another check")]
        public void OtherMessagesHaveNoSubject(string message)
        {
            // Only an AADSTS700213 error names the subject Dataverse presented
            Assert.That(FederatedCredentialHelper.ParseSubject(message), Is.Null);
        }

        [TestCase("sb://contoso.servicebus.windows.net", "orders", "sb://contoso.servicebus.windows.net/orders")]
        [TestCase("sb://contoso.servicebus.windows.net/", "orders", "sb://contoso.servicebus.windows.net/orders")]
        [TestCase("sb://contoso.servicebus.windows.net/", "/orders", "sb://contoso.servicebus.windows.net/orders")]
        [TestCase("sb://contoso.servicebus.windows.net/", null, "sb://contoso.servicebus.windows.net")]
        public void TheEndpointAddressJoinsNamespaceAndPath(string namespaceAddress, string path, string expected)
        {
            // Dataverse keeps the namespace without a trailing slash, so it can't simply be concatenated
            Assert.That(FederatedCredentialForm.Address(namespaceAddress, path), Is.EqualTo(expected));
        }
        [TestCase("SB test queue", "dataverse-sb-test-queue")]
        [TestCase("  Orders (prod) / EU ", "dataverse-orders-prod-eu")]
        [TestCase("Orders_queue2", "dataverse-orders_queue2")]
        [TestCase(null, "dataverse")]
        public void TheCredentialNameIsSuggestedFromTheEndpoint(string endpointName, string expected)
        {
            Assert.That(FederatedCredentialForm.SuggestName(endpointName), Is.EqualTo(expected));
        }

        [Test]
        public void ASuggestedNameFitsAzuresLimit()
        {
            var name = FederatedCredentialForm.SuggestName(new string('a', 200));
            Assert.That(name.Length, Is.EqualTo(120));
        }

        [Test]
        public void NoJobsMeansNoPostYet()
        {
            var status = FederatedCredentialHelper.Analyze(new FederatedCredentialJob[0]);
            Assert.That(status.State, Is.EqualTo(FederatedCredentialState.NoJobs));
            Assert.That(status.Subject, Is.Null);
            Assert.That(FederatedCredentialForm.Guidance(status), Does.Contain("trigger it once"));
        }

        [Test]
        public void NoFederatedCredentialIsRecognised()
        {
            var status = FederatedCredentialHelper.Analyze(new[] { Job(1, 10, NoCredentialMessage) });
            Assert.That(status.State, Is.EqualTo(FederatedCredentialState.NoCredential));
            Assert.That(status.Subject, Is.Null);
            Assert.That(FederatedCredentialForm.Guidance(status), Does.Contain("placeholder value"));
        }

        [Test]
        public void TheNewestJobDecidesTheState()
        {
            var status = FederatedCredentialHelper.Analyze(new[]
            {
                Job(1, 10, NoCredentialMessage),
                Job(3, 10, MismatchMessage),
                Job(2, 31, "Something else"),
            });

            Assert.That(status.State, Is.EqualTo(FederatedCredentialState.SubjectMismatch));
            Assert.That(status.Subject, Is.EqualTo(Subject));
            Assert.That(FederatedCredentialForm.Guidance(status), Does.Contain("exactly that value"));
        }

        [Test]
        public void AfterASuccessTheEarlierSubjectIsStillShown()
        {
            var status = FederatedCredentialHelper.Analyze(new[]
            {
                Job(1, 10, MismatchMessage),
                Job(2, FederatedCredentialHelper.StatusSucceeded, null),
            });

            Assert.That(status.State, Is.EqualTo(FederatedCredentialState.Succeeded));
            Assert.That(status.Subject, Is.EqualTo(Subject));
            Assert.That(FederatedCredentialForm.Guidance(status), Does.Contain("succeeded").And.Contain("earlier failed post"));
        }

        [Test]
        public void AnyOtherErrorIsShownAsItIs()
        {
            var status = FederatedCredentialHelper.Analyze(new[] { Job(1, 31, "40103: Invalid authorization token signature") });
            Assert.That(status.State, Is.EqualTo(FederatedCredentialState.Other));
            Assert.That(FederatedCredentialForm.Guidance(status), Does.Contain("Invalid authorization token signature"));
        }

        [Test]
        public void TheIssuerIsTheTenantsV2Endpoint()
        {
            var tenant = new Guid("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
            Assert.That(FederatedCredentialHelper.Issuer(tenant), Is.EqualTo("https://login.microsoftonline.com/aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee/v2.0"));
            Assert.That(FederatedCredentialHelper.Audience, Is.EqualTo("api://AzureADTokenExchange"));
        }

        [Test]
        public void TheJobsAreTheNewestOfTheEndpointsSteps()
        {
            var steps = new[] { Guid.NewGuid(), Guid.NewGuid() };
            var service = new RecordingOrganizationService
            {
                OnRetrieveMultiple = q => new EntityCollection
                {
                    Entities =
                    {
                        new Entity("asyncoperation", Guid.NewGuid())
                        {
                            ["message"] = MismatchMessage,
                            ["friendlymessage"] = "The plug-in failed.",
                            ["statuscode"] = new OptionSetValue(10),
                            ["createdon"] = new DateTime(2026, 12, 1),
                        }
                    }
                }
            };

            var jobs = FederatedCredentialHelper.RetrieveRecentJobs(service, steps);

            var query = service.Queries.Single();
            Assert.That(query.EntityName, Is.EqualTo("asyncoperation"));
            var condition = query.Criteria.Conditions.Single();
            Assert.That(condition.AttributeName, Is.EqualTo("owningextensionid"));
            Assert.That(condition.Operator, Is.EqualTo(ConditionOperator.In));
            Assert.That(condition.Values, Is.EquivalentTo(steps.Cast<object>()));
            Assert.That(query.Orders.Single().AttributeName, Is.EqualTo("createdon"));
            Assert.That(query.Orders.Single().OrderType, Is.EqualTo(OrderType.Descending));

            Assert.That(jobs.Single().StatusCode, Is.EqualTo(10));
            Assert.That(FederatedCredentialHelper.ParseSubject(jobs.Single().Message), Is.EqualTo(Subject));
        }

        [Test]
        public void AnEndpointWithoutStepsHasNoJobsToRead()
        {
            var service = new RecordingOrganizationService();
            Assert.That(FederatedCredentialHelper.RetrieveRecentJobs(service, new Guid[0]), Is.Empty);
            Assert.That(service.Queries, Is.Empty);
        }

        // As Dataverse wrote it when Service Bus refused the token: ids anonymised
        private const string UnauthorizedMessage = @"Plugin Trace:

[Microsoft.Crm.ServiceBus: Microsoft.Crm.ServiceBus.ServiceBusPlugin]
[00000000-0000-0000-0000-00000000000a: Orders: Update of account]



Error Message:

Exception type: System.ServiceModel.FaultException`1[Microsoft.Xrm.Sdk.OrganizationServiceFault]
Message: Put token failed. status-code: 401, status-description: Generic: .
For troubleshooting information, see https://aka.ms/azsdk/net/servicebus/exceptions/troubleshoot.Detail: 
<OrganizationServiceFault xmlns:i=""http://www.w3.org/2001/XMLSchema-instance"" xmlns=""http://schemas.microsoft.com/xrm/2011/Contracts"">
  <ActivityId>00000000-0000-0000-0000-00000000000b</ActivityId>
  <ErrorCode>-2147204747</ErrorCode>
  <Message>Put token failed. status-code: 401, status-description: Generic: .
For troubleshooting information, see https://aka.ms/azsdk/net/servicebus/exceptions/troubleshoot.</Message>
  <ExceptionRetriable>false</ExceptionRetriable>
</OrganizationServiceFault>";

        [Test]
        public void ServiceBusRefusingTheTokenIsRecognised()
        {
            var status = FederatedCredentialHelper.Analyze(new[] { Job(1, 31, UnauthorizedMessage) });

            Assert.That(status.State, Is.EqualTo(FederatedCredentialState.ServiceBusUnauthorized));
            var guidance = FederatedCredentialForm.Guidance(status);
            Assert.That(guidance, Does.Not.StartWith("Plugin Trace"));
            Assert.That(guidance, Does.Contain("Data Sender").And.Contain("doesn't retry"));
        }

        // When the role was removed from the app on the queue the path names; ids anonymised
        private const string MissingClaimMessage = "Unauthorized access. 'Send' claim(s) are required to perform this operation. " +
            "Resource: 'sb://contoso.servicebus.windows.net/orders'. TrackingId:00000000-0000-0000-0000-00000000000c_G3, " +
            "SystemTracker:gateway10, Timestamp:2026-12-09T21:00:00";

        [Test]
        public void AMissingSendClaimIsRecognisedWithItsResource()
        {
            var status = FederatedCredentialHelper.Analyze(new[] { Job(1, 31, MissingClaimMessage) });

            Assert.That(status.State, Is.EqualTo(FederatedCredentialState.ServiceBusUnauthorized));
            Assert.That(status.MissingClaim, Is.EqualTo("Send"));
            Assert.That(status.Resource, Is.EqualTo("sb://contoso.servicebus.windows.net/orders"));
            Assert.That(FederatedCredentialForm.Guidance(status),
                Does.Contain("lacks the 'Send' permission on sb://contoso.servicebus.windows.net/orders").And.Contain("Data Sender"));
        }

        [Test]
        public void APutToken401PointsAtThePathFirst()
        {
            var status = FederatedCredentialHelper.Analyze(new[] { Job(1, 31, UnauthorizedMessage) });

            Assert.That(status.MissingClaim, Is.Null);
            Assert.That(FederatedCredentialForm.Guidance(status), Does.Contain("Check the path first"));
        }
        [Test]
        public void TheErrorIsReadFromTheTraceMessage()
        {
            var summary = FederatedCredentialHelper.ErrorSummary(new FederatedCredentialJob { Message = UnauthorizedMessage });
            Assert.That(summary, Does.StartWith("Put token failed. status-code: 401"));
            Assert.That(summary, Does.Not.Contain("Plugin Trace").And.Not.Contain("OrganizationServiceFault"));
        }

        [Test]
        public void WithoutATraceMessageTheFaultMessageIsUsed()
        {
            var job = new FederatedCredentialJob { Message = "<OrganizationServiceFault><Message>Queue &amp; topic not found</Message></OrganizationServiceFault>" };
            Assert.That(FederatedCredentialHelper.ErrorSummary(job), Is.EqualTo("Queue & topic not found"));
        }

        [Test]
        public void WithoutEitherTheFriendlyMessageIsUsed()
        {
            var job = new FederatedCredentialJob { Message = "Plugin Trace:\n[something]", FriendlyMessage = "A configuration issue is preventing authentication." };
            Assert.That(FederatedCredentialHelper.ErrorSummary(job), Is.EqualTo("A configuration issue is preventing authentication."));
        }

        [Test]
        public void AFailureAfterAMismatchKeepsTheSubject()
        {
            var status = FederatedCredentialHelper.Analyze(new[]
            {
                Job(2, 31, UnauthorizedMessage),
                Job(1, 31, MismatchMessage),
            });

            Assert.That(status.State, Is.EqualTo(FederatedCredentialState.ServiceBusUnauthorized));
            Assert.That(status.Subject, Is.EqualTo(Subject));
            Assert.That(status.SubjectSeenOn, Is.EqualTo(new DateTime(2026, 12, 1)));
        }

        [TestCase(0)]
        [TestCase(20)]
        public void AResentJobIsRunningNotFailed(int statusCode)
        {
            // A resent job keeps its old error until it runs again
            var status = FederatedCredentialHelper.Analyze(new[] { Job(1, statusCode, MismatchMessage) });
            Assert.That(status.State, Is.EqualTo(FederatedCredentialState.Running));
            Assert.That(status.Subject, Is.EqualTo(Subject));
        }

        [Test]
        public void OnlyThePostsSinceTheLastSuccessAreResent()
        {
            var jobs = new[]
            {
                Job(6, 31, UnauthorizedMessage),
                Job(5, 10, MismatchMessage),
                Job(4, 20, null),
                Job(3, 30, null),
                Job(2, 31, MismatchMessage),
            };

            var resendable = FederatedCredentialHelper.Resendable(jobs);

            Assert.That(resendable.Select(job => job.CreatedOn.Value.Day), Is.EqualTo(new[] { 6, 5 }));
        }

        [Test]
        public void ResendingSetsTheJobsBackToReady()
        {
            var service = new RecordingOrganizationService { OnExecute = request => new UpdateResponse() };
            var jobs = new[] { Job(2, 31, UnauthorizedMessage), Job(1, 10, MismatchMessage) };

            FederatedCredentialHelper.Resend(service, jobs);

            var targets = service.Requests.Cast<UpdateRequest>().Select(request => request.Target).ToList();
            Assert.That(targets.Select(target => target.Id), Is.EqualTo(jobs.Select(job => job.Id)));
            Assert.That(targets.All(target => target.LogicalName == "asyncoperation"
                && target.GetAttributeValue<OptionSetValue>("statecode").Value == 0
                && target.GetAttributeValue<OptionSetValue>("statuscode").Value == 0
                && target.Attributes.Count == 2), Is.True);
        }

        [Test]
        public void ASubjectOutsideTheLatestJobsIsLookedUp()
        {
            var steps = new[] { Guid.NewGuid() };
            var service = new RecordingOrganizationService
            {
                OnRetrieveMultiple = q => q.Criteria.Conditions.Any(condition => condition.AttributeName == "message")
                    ? new EntityCollection { Entities = { JobEntity(1, 31, MismatchMessage) } }
                    : new EntityCollection { Entities = { JobEntity(2, 30, null) } }
            };

            var status = FederatedCredentialHelper.Analyze(FederatedCredentialHelper.RetrieveRecentJobs(service, steps));

            Assert.That(service.Queries.Count, Is.EqualTo(2));
            var lookup = service.Queries[1].Criteria.Conditions.Single(condition => condition.AttributeName == "message");
            Assert.That(lookup.Operator, Is.EqualTo(ConditionOperator.Like));
            Assert.That(lookup.Values.Single(), Is.EqualTo("%AADSTS700213%"));
            Assert.That(status.State, Is.EqualTo(FederatedCredentialState.Succeeded));
            Assert.That(status.Subject, Is.EqualTo(Subject));
        }

        [Test, Apartment(ApartmentState.STA)]
        public void TheDialogFallsBackToTheRememberedSubject()
        {
            // Dataverse cleared the message when the resent post succeeded
            var service = JobService(JobEntity(2, 30, null));
            var remembered = new FederatedSubject { Subject = Subject, SeenOn = new DateTime(2026, 12, 1) };

            using (var form = new FederatedCredentialForm(service, IdentityEndpoint(), new[] { Guid.NewGuid() }, remembered))
            {
                LoadStatus(form);

                Assert.That(Field<TextBox>(form, "txtValue").Text, Is.EqualTo(Subject));
                Assert.That(Field<Label>(form, "lblStatus").Text, Does.Contain("succeeded").And.Contain("saw on"));
            }
        }

        [Test, Apartment(ApartmentState.STA)]
        public void TheDialogRemembersANewSubjectAndOffersTheResend()
        {
            var service = JobService(JobEntity(1, 10, MismatchMessage));
            string kept = null;

            using (var form = new FederatedCredentialForm(service, IdentityEndpoint(), new[] { Guid.NewGuid() }, null, (subject, seenOn) => kept = subject))
            {
                LoadStatus(form);

                Assert.That(kept, Is.EqualTo(Subject));
                var resend = Field<Button>(form, "btnResend");
                Assert.That(resend.Enabled, Is.True);
                Assert.That(resend.Text, Does.Contain("(1)"));
                Assert.That(Field<TextBox>(form, "txtError").Text, Does.Contain("AADSTS700213"));
            }
        }

        // When the identity was deleted: Dataverse fails the post at once
        private const string NoIdentityMessage = "System.ServiceModel.FaultException`1[Microsoft.Xrm.Sdk.OrganizationServiceFault]: " +
            "ManagedIdentityId is not set for auth type 'ManagedIdentity'";

        [Test]
        public void APostWithoutAnIdentityIsRecognised()
        {
            var status = FederatedCredentialHelper.Analyze(new[] { Job(2, 31, NoIdentityMessage), Job(1, 31, MismatchMessage) });

            Assert.That(status.State, Is.EqualTo(FederatedCredentialState.NoIdentity));
            Assert.That(status.Subject, Is.EqualTo(Subject), "The old subject is still shown");
            Assert.That(FederatedCredentialForm.Guidance(status), Does.Contain("no managed identity").And.Contain("new value"));
        }

        [Test]
        public void WithoutAnIdentityTheErrorIsShownToo()
        {
            var status = FederatedCredentialHelper.Analyze(new[] { Job(1, 31, NoIdentityMessage) });

            Assert.That(FederatedCredentialForm.NoIdentityGuidance(status),
                Does.Contain("Choose one in Update Service Endpoint").And.Contain("Error: ").And.Contain("ManagedIdentityId is not set"));
        }

        [Test, Apartment(ApartmentState.STA)]
        public void WithoutAnIdentityFailedPostsCanNotBeResent()
        {
            var service = JobService(JobEntity(1, 31, NoIdentityMessage));
            var endpoint = IdentityEndpoint();
            endpoint.SetManagedIdentity(null, null);

            using (var form = new FederatedCredentialForm(service, endpoint, new[] { Guid.NewGuid() }))
            {
                LoadStatus(form);

                var resend = Field<Button>(form, "btnResend");
                Assert.That(resend.Text, Does.Contain("(1)"), "The failed post is still counted");
                Assert.That(resend.Enabled, Is.False, "A resent post would fail the same way");
                Assert.That(Field<ToolTip>(form, "m_toolTip").GetToolTip(resend), Is.EqualTo("Link a managed identity first"));
                Assert.That(Field<TextBox>(form, "txtIssuer").Text, Is.Empty);
                Assert.That(Field<Label>(form, "lblStatus").Text, Does.Contain("no managed identity"));
            }
        }
        private static RecordingOrganizationService JobService(Entity job)
        {
            return new RecordingOrganizationService
            {
                OnRetrieveMultiple = q => q.EntityName == "asyncoperation"
                    ? new EntityCollection { Entities = { job } }
                    : new EntityCollection
                    {
                        Entities =
                        {
                            new Entity(q.EntityName, Guid.NewGuid())
                            {
                                ["name"] = "Orders Identity",
                                ["applicationid"] = Guid.NewGuid(),
                                ["tenantid"] = new Guid("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
                            }
                        }
                    }
            };
        }

        private static CrmServiceEndpoint IdentityEndpoint()
        {
            var endpoint = new CrmServiceEndpoint(null)
            {
                Name = "Orders queue",
                Contract = CrmServiceEndpointContract.PersistentQueue,
                AuthType = CrmServiceEndpointAuthType.ManagedIdentity,
                NamespaceAddress = "sb://contoso.servicebus.windows.net",
                Path = "orders",
            };
            endpoint.SetManagedIdentity(Guid.NewGuid(), "Orders Identity");
            return endpoint;
        }

        private static void LoadStatus(FederatedCredentialForm form)
        {
            typeof(FederatedCredentialForm).GetMethod("LoadStatus", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, null);
        }

        private static T Field<T>(FederatedCredentialForm form, string name)
        {
            return (T)typeof(FederatedCredentialForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
        }

        private static Entity JobEntity(int day, int status, string message) => new Entity("asyncoperation", Guid.NewGuid())
        {
            ["message"] = message,
            ["statuscode"] = new OptionSetValue(status),
            ["createdon"] = new DateTime(2026, 12, day),
        };
        private static FederatedCredentialJob Job(int day, int status, string message) => new FederatedCredentialJob
        {
            Id = Guid.NewGuid(),
            CreatedOn = new DateTime(2026, 12, day),
            StatusCode = status,
            Message = message,
        };
    }
}
