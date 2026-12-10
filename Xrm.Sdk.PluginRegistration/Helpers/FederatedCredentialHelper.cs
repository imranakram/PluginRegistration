namespace Xrm.Sdk.PluginRegistration.Helpers
{
    using Microsoft.Xrm.Sdk;
    using Microsoft.Xrm.Sdk.Messages;
    using Microsoft.Xrm.Sdk.Query;
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net;
    using System.Text.RegularExpressions;

    /// <summary>
    /// What the latest system jobs of a managed identity service endpoint say about its federated credential.
    /// </summary>
    public enum FederatedCredentialState
    {
        /// <summary>No step of the endpoint has run yet.</summary>
        NoJobs,

        /// <summary>AADSTS70025: the app registration has no federated credential at all.</summary>
        NoCredential,

        /// <summary>AADSTS700213: a federated credential exists, but not for the subject Dataverse presented.</summary>
        SubjectMismatch,

        /// <summary>
        /// The token exchange worked, but Service Bus refused the post. Two forms are seen: "Unauthorized
        /// access. 'Send' claim(s) are required ... Resource: '...'" when the app lacks the role on the
        /// queue, and "Put token failed. status-code: 401" when the path names a queue the app has no
        /// role on.
        /// </summary>
        ServiceBusUnauthorized,

        /// <summary>The latest post succeeded.</summary>
        Succeeded,

        /// <summary>The latest post is queued or running, for example just after it was resent.</summary>
        Running,

        /// <summary>
        /// "ManagedIdentityId is not set for auth type 'ManagedIdentity'": the post ran while the endpoint had
        /// no identity, because it was deleted. Such posts fail at once, without retries.
        /// </summary>
        NoIdentity,

        /// <summary>The latest job is waiting, failed or still running for another reason.</summary>
        Other
    }

    public sealed class FederatedCredentialJob
    {
        public Guid Id { get; set; }

        public DateTime? CreatedOn { get; set; }

        /// <summary>The full error: the plug-in trace, then the fault.</summary>
        public string Message { get; set; }

        /// <summary>Dataverse's short text for users; often just the fault's message.</summary>
        public string FriendlyMessage { get; set; }

        public int StatusCode { get; set; }
    }

    public sealed class FederatedCredentialStatus
    {
        public FederatedCredentialState State { get; set; }

        /// <summary>The subject Dataverse presented, from the latest AADSTS700213 error; null when no job had one.</summary>
        public string Subject { get; set; }

        /// <summary>When the job that named the subject was created.</summary>
        public DateTime? SubjectSeenOn { get; set; }

        /// <summary>The latest job, or null when there is none.</summary>
        public FederatedCredentialJob NewestJob { get; set; }

        /// <summary>For a refused post: the claim Service Bus asked for, such as Send; null for a "Put token" 401.</summary>
        public string MissingClaim { get; set; }

        /// <summary>For a refused post: the resource Service Bus named, when it named one.</summary>
        public string Resource { get; set; }
    }

    /// <summary>
    /// Helps set up the federated identity credential Dataverse needs to post to Service Bus with a
    /// managed identity. Microsoft doesn't document this yet. The subject includes a hash that differs
    /// for every endpoint and can't be computed, so it is read from the error of a failed post.
    /// </summary>
    /// <remarks>
    /// Seen in Dataverse: a failed token exchange (AADSTS70025, AADSTS700213) leaves the job Waiting,
    /// retried about every 5 minutes, and Failed after 4 tries. A Service Bus 401 isn't retriable, so
    /// the job fails at once. A Failed or Waiting job can be resubmitted by setting it back to Ready;
    /// when it then succeeds, Dataverse clears its message, and with it the subject.
    /// </remarks>
    public static class FederatedCredentialHelper
    {
        #region Public Fields

        public const string Audience = "api://AzureADTokenExchange";

        /// <summary>asyncoperation statuscode values.</summary>
        public const int StatusWaitingForResources = 0;

        public const int StatusWaiting = 10;

        public const int StatusInProgress = 20;

        public const int StatusSucceeded = 30;

        public const int StatusFailed = 31;

        public const string NoCredentialCode = "AADSTS70025";

        public const string SubjectMismatchCode = "AADSTS700213";

        public const string NoIdentityText = "ManagedIdentityId is not set for auth type";

        #endregion Public Fields

        #region Private Fields

        private static readonly Regex SubjectPattern = new Regex(@"subject\s+'([^']+)'", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // "Message: <text> ... Detail: <fault xml>" in the plug-in trace Dataverse writes
        private static readonly Regex TraceMessagePattern = new Regex(@"^\s*Message:\s*(.+?)\s*(?:Detail:|\z)", RegexOptions.Singleline | RegexOptions.Multiline | RegexOptions.CultureInvariant);

        private static readonly Regex FaultMessagePattern = new Regex(@"<Message>(.*?)</Message>", RegexOptions.Singleline | RegexOptions.CultureInvariant);

        private static readonly Regex MissingClaimPattern = new Regex(@"Unauthorized access\.?\s*'(\w+)' claim\(s\) are required", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex ResourcePattern = new Regex(@"Resource:\s*'([^']+)'", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex PutTokenUnauthorizedPattern = new Regex(@"Put token failed\.?\s*status-code:\s*401", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        #endregion Private Fields

        #region Public Methods

        /// <summary>
        /// Reads the jobs from latest to oldest. The state comes from the latest job; the subject from the
        /// latest job that names one, so it is still shown after the credential was fixed.
        /// </summary>
        public static FederatedCredentialStatus Analyze(IEnumerable<FederatedCredentialJob> jobs)
        {
            var ordered = (jobs ?? Enumerable.Empty<FederatedCredentialJob>())
                .Where(job => job != null)
                .OrderByDescending(job => job.CreatedOn ?? DateTime.MinValue)
                .ToList();

            var named = ordered.FirstOrDefault(job => ParseSubject(Text(job)) != null);
            var status = new FederatedCredentialStatus
            {
                NewestJob = ordered.FirstOrDefault(),
                Subject = named == null ? null : ParseSubject(Text(named)),
                SubjectSeenOn = named?.CreatedOn,
            };

            var newest = status.NewestJob;
            var text = Text(newest);
            if (newest == null)
            {
                status.State = FederatedCredentialState.NoJobs;
            }
            else if (newest.StatusCode == StatusSucceeded)
            {
                status.State = FederatedCredentialState.Succeeded;
            }
            else if (newest.StatusCode == StatusWaitingForResources || newest.StatusCode == StatusInProgress)
            {
                // A resent job keeps its old error until it runs again
                status.State = FederatedCredentialState.Running;
            }
            else if (Contains(text, NoIdentityText))
            {
                status.State = FederatedCredentialState.NoIdentity;
            }
            else if (ParseSubject(text) != null)
            {
                status.State = FederatedCredentialState.SubjectMismatch;
            }
            else if (Contains(text, NoCredentialCode))
            {
                status.State = FederatedCredentialState.NoCredential;
            }
            else if (text != null && MissingClaimPattern.IsMatch(text))
            {
                status.State = FederatedCredentialState.ServiceBusUnauthorized;
                status.MissingClaim = MissingClaimPattern.Match(text).Groups[1].Value;
                var resource = ResourcePattern.Match(text);
                status.Resource = resource.Success ? resource.Groups[1].Value : null;
            }
            else if (text != null && PutTokenUnauthorizedPattern.IsMatch(text))
            {
                status.State = FederatedCredentialState.ServiceBusUnauthorized;
            }
            else
            {
                status.State = FederatedCredentialState.Other;
            }

            return status;
        }

        /// <summary>
        /// The error itself, without the plug-in trace header that always comes first: the trace's
        /// "Message:" up to "Detail:", else the fault's &lt;Message&gt;, else the friendly message.
        /// </summary>
        public static string ErrorSummary(FederatedCredentialJob job)
        {
            if (job == null)
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(job.Message))
            {
                var trace = TraceMessagePattern.Match(job.Message);
                if (trace.Success && trace.Groups[1].Value.Trim().Length > 0)
                {
                    return trace.Groups[1].Value.Trim();
                }

                var fault = FaultMessagePattern.Match(job.Message);
                if (fault.Success && fault.Groups[1].Value.Trim().Length > 0)
                {
                    return WebUtility.HtmlDecode(fault.Groups[1].Value.Trim());
                }
            }

            return string.IsNullOrWhiteSpace(job.FriendlyMessage) ? job.Message?.Trim() : job.FriendlyMessage.Trim();
        }

        public static string Issuer(Guid tenantId)
        {
            return $"https://login.microsoftonline.com/{tenantId:D}/v2.0";
        }

        /// <summary>
        /// The subject in an AADSTS700213 error ("... presented assertion subject '/eid1/...'"), or null.
        /// </summary>
        public static string ParseSubject(string message)
        {
            if (!Contains(message, SubjectMismatchCode))
            {
                return null;
            }

            var match = SubjectPattern.Match(message);
            return match.Success ? match.Groups[1].Value : null;
        }

        /// <summary>
        /// The posts that never arrived since the endpoint last worked: the Failed and Waiting jobs newer
        /// than the latest success. Older ones would send stale data, so they are left alone.
        /// </summary>
        public static List<FederatedCredentialJob> Resendable(IEnumerable<FederatedCredentialJob> jobs)
        {
            var ordered = (jobs ?? Enumerable.Empty<FederatedCredentialJob>())
                .Where(job => job != null)
                .OrderByDescending(job => job.CreatedOn ?? DateTime.MinValue);

            return ordered
                .TakeWhile(job => job.StatusCode != StatusSucceeded)
                .Where(job => job.StatusCode == StatusFailed || job.StatusCode == StatusWaiting)
                .ToList();
        }

        /// <summary>
        /// Sets each job back to Ready, so the asynchronous service posts it again straight away.
        /// </summary>
        public static void Resend(IOrganizationService service, IEnumerable<FederatedCredentialJob> jobs)
        {
            if (service == null)
            {
                throw new ArgumentNullException(nameof(service));
            }

            foreach (var job in jobs ?? Enumerable.Empty<FederatedCredentialJob>())
            {
                service.Execute(new UpdateRequest
                {
                    Target = new Entity("asyncoperation", job.Id)
                    {
                        ["statecode"] = new OptionSetValue(0),
                        ["statuscode"] = new OptionSetValue(0),
                    }
                });
            }
        }

        /// <summary>
        /// The latest system jobs of the endpoint's steps: each post to Service Bus runs as one.
        /// </summary>
        public static List<FederatedCredentialJob> RetrieveRecentJobs(IOrganizationService service, ICollection<Guid> stepIds, int count = 25)
        {
            if (service == null)
            {
                throw new ArgumentNullException(nameof(service));
            }

            if (stepIds == null || stepIds.Count == 0)
            {
                return new List<FederatedCredentialJob>();
            }

            var recent = Query(stepIds, count);
            var jobs = service.RetrieveMultiple(recent).Entities.Select(ToJob).ToList();

            // After many good posts the one that named the subject is no longer among the latest
            if (!jobs.Any(job => ParseSubject(Text(job)) != null))
            {
                var named = Query(stepIds, 1);
                named.Criteria.AddCondition("message", ConditionOperator.Like, "%" + SubjectMismatchCode + "%");
                jobs.AddRange(service.RetrieveMultiple(named).Entities.Select(ToJob).Where(job => jobs.All(known => known.Id != job.Id)));
            }

            return jobs;
        }

        #endregion Public Methods

        #region Private Methods

        private static QueryExpression Query(ICollection<Guid> stepIds, int count)
        {
            var query = new QueryExpression("asyncoperation")
            {
                ColumnSet = new ColumnSet("message", "friendlymessage", "statuscode", "createdon"),
                TopCount = count,
                Orders = { new OrderExpression("createdon", OrderType.Descending) }
            };
            query.Criteria.AddCondition("owningextensionid", ConditionOperator.In, stepIds.Cast<object>().ToArray());
            return query;
        }

        private static FederatedCredentialJob ToJob(Entity entity)
        {
            return new FederatedCredentialJob
            {
                Id = entity.Id,
                CreatedOn = entity.GetAttributeValue<DateTime?>("createdon"),
                Message = entity.GetAttributeValue<string>("message"),
                FriendlyMessage = entity.GetAttributeValue<string>("friendlymessage"),
                StatusCode = entity.GetAttributeValue<OptionSetValue>("statuscode")?.Value ?? 0,
            };
        }

        /// <summary>Both texts: the AADSTS details are in message, but tolerate them in either.</summary>
        private static string Text(FederatedCredentialJob job)
        {
            if (job == null)
            {
                return null;
            }

            var parts = new[] { job.Message, job.FriendlyMessage }.Where(text => !string.IsNullOrWhiteSpace(text)).ToArray();
            return parts.Length == 0 ? null : string.Join(Environment.NewLine, parts);
        }

        private static bool Contains(string message, string code)
        {
            return message != null && message.IndexOf(code, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        #endregion Private Methods
    }
}
