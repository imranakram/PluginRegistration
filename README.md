# Plugin Registration for XrmToolBox

Register and manage plug-ins, custom workflow activities, steps, images, webhooks, service endpoints and Custom APIs in Microsoft Dataverse and Dynamics 365, from inside [XrmToolBox](https://www.xrmtoolbox.com/).

![Plugin Registration](https://raw.githubusercontent.com/imranakram/PluginRegistration/master/docs/images/plugin-registration.png)

Questions, bugs and ideas: [GitHub Issues](https://github.com/imranakram/PluginRegistration/issues)

## Getting started

1. In XrmToolBox, open the **Tool Library**, search for **Plugin Registration** and install it.
2. Connect to an environment and open the tool. The tree shows everything registered in the environment, grouped by assembly.
3. Use the **Register** menu, or right-click a node in the tree, to register something new. Select a node to see its properties, and use **Update** or **Unregister** to change or remove it.

![The Register menu](https://raw.githubusercontent.com/imranakram/PluginRegistration/master/docs/images/register-menu.png)

Try changes in a development or test environment before making them in production.

## Features

### Plug-in assemblies and packages
- Register an assembly and choose which of its [plug-ins](https://learn.microsoft.com/power-apps/developer/data-platform/plug-ins) and [custom workflow activities](https://learn.microsoft.com/power-apps/developer/data-platform/workflow/workflow-extensions) to register, with sandbox isolation and database storage. On-premises environments can also store the assembly on disk or in the GAC.
- Update an assembly with a new build and register any plug-ins added to it. A build that no longer contains a registered plug-in is refused until that plug-in is unregistered.
- Updating an assembly also brings in new input and output arguments of its custom workflow activities. Microsoft [recommends a new assembly version](https://learn.microsoft.com/power-apps/developer/data-platform/workflow/workflow-extensions#manage-changes-to-custom-workflow-activities) when arguments change, but updating in place is often the practical choice, especially when plug-ins share the assembly. So the tool lets you, after a warning: if an argument is removed, changes type or becomes required, it lists those changes and you choose to update anyway or cancel. Added optional arguments go through without a question.

![Warning before an update changes workflow activity arguments](https://raw.githubusercontent.com/imranakram/PluginRegistration/master/docs/images/workflow-arguments-warning.png)

- Register and update [plug-in packages](https://learn.microsoft.com/power-apps/developer/data-platform/build-and-package): NuGet packages that carry the assemblies your plug-ins depend on, so you don't have to merge them into one assembly.
- Link a [managed identity](https://learn.microsoft.com/power-platform/admin/set-up-managed-identity) to an assembly or package, and create, edit or delete identities (Dataverse online only). Plug-ins can then get tokens for Azure resources without a stored secret. Before an identity is deleted, the tool lists the assemblies, packages and service endpoints that use it: Dataverse doesn't stop the delete, it unlinks them all.

### Steps and images
- Register steps on a message and table, with filtering attributes, stage, synchronous or asynchronous execution, execution order, the user to run as, and secure and unsecure configuration. Microsoft's [Register a plug-in](https://learn.microsoft.com/power-apps/developer/data-platform/register-plug-in) explains each field, and the [event framework](https://learn.microsoft.com/power-apps/developer/data-platform/event-framework) explains the stages.
- **Message** and **Primary Entity** are searchable: type any part of a name. Custom API messages are marked *Custom API*, so typing "custom api" lists them all. A primary entity of *none* means every table on a message like Update, and no table on a message that has none, such as a global Custom API.

![Searching for Custom API messages in Register New Step](https://raw.githubusercontent.com/imranakram/PluginRegistration/master/docs/images/step-message-search.png)

- **Run in User's Context** runs the step as another user; see [impersonate a user](https://learn.microsoft.com/power-apps/developer/data-platform/impersonate-a-user). Asynchronous steps run after the operation in the [asynchronous service](https://learn.microsoft.com/power-apps/developer/data-platform/asynchronous-service), always in Post-operation.
- Enable or disable a single step, or all steps of an assembly at once.
- Add pre-images and post-images with the columns they should hold. Pick only the columns your plug-in reads: an image with all columns slows every operation the step runs on.
- Only [some messages support images](https://learn.microsoft.com/power-apps/developer/data-platform/register-plug-in#messages-that-support-entity-images): Create, Update, Delete, Assign, SetState, Merge and a few others. **Register New Image** is greyed out on a step on any other message, Custom API messages included, and its tooltip says why. A step on Create can only have a post-image, and one on Delete only a pre-image.

### Webhooks and service endpoints
- Register [webhooks](https://learn.microsoft.com/power-apps/developer/data-platform/use-webhooks) with HTTP header, webhook key or query string authentication, and register steps on them.
- Register [Azure service endpoints](https://learn.microsoft.com/power-apps/developer/data-platform/azure-integration): Service Bus queues and topics, Event Hubs, one-way, two-way and REST relays, and Event Grid, with a SAS key, SAS token or access key. Register steps on them to send the execution context to Azure.

![Register New Service Endpoint](https://raw.githubusercontent.com/imranakram/PluginRegistration/master/docs/images/service-endpoint.png)

#### Service Bus with a managed identity
A Service Bus queue endpoint can authenticate with a managed identity instead of a SAS key or token, so no secret is stored anywhere (Dataverse online only). Dataverse supports this, but Microsoft doesn't document it yet, and its own Plug-in Registration Tool can't set it up.

**How it works.** The identity is an app registration in Microsoft Entra ID. On that app registration you add a *federated credential*: a trust rule, not a secret. It says "accept a token from this **issuer** with exactly this **subject** and this **audience**". When Dataverse posts to the queue, Entra ID gives it a short-lived token with that subject, and Dataverse exchanges it for a Service Bus token. Nothing expires or needs rotating, but the subject has to match exactly.

The Azure portal labels the subject **Value**, while Dataverse's errors and the Microsoft Graph API call it **subject**. The tool shows it as **Value (Subject)**.

**Set it up**
1. In **Register New Service Endpoint**, choose type **Queue** and authentication **Managed identity**, then pick or create the identity (the app registration's client ID and tenant ID).
2. In Azure, give the app registration the **Azure Service Bus Data Sender** role on the queue or its namespace.
3. Register an asynchronous step on the endpoint and trigger it once. The post fails with AADSTS70025, because the app has no federated credential yet. Dataverse only shows the subject once one exists.
4. Right-click the endpoint and choose **Federated Credential Details**. In the app registration, go to **Certificates & secrets > Federated credentials > Add credential**, and fill it in from the dialog:
   - **Federated credential scenario**: *Other issuer*
   - **Issuer**: copy it from the dialog
   - **Type**: *Explicit subject identifier*
   - **Value**: any placeholder for now, such as `placeholder`
   - **Name**: copy the suggested name, or choose your own
   - **Audience**: leave Azure's default, `api://AzureADTokenExchange`
5. Trigger the step again. The post now fails with AADSTS700213, whose error holds the real subject. Click **Refresh** in the dialog to show it in **Value (Subject)**.
6. In Azure, edit the credential, replace the placeholder in **Value** with the copied **Value (Subject)**, and save. Trigger the step again, or click **Resend Failed Posts** in the dialog. The next post succeeds, and the dialog says so.

**Retries and lost posts.** When Dataverse can't get a token (AADSTS70025 or AADSTS700213), it keeps the post *Waiting* and retries it about every 5 minutes, then marks it *Failed* after 4 tries. When Service Bus refuses the token (a 401 on "Put token"), the post fails at once, without retries. Fixing the credential or the role later doesn't bring failed posts back. **Resend Failed Posts** sets the failed and waiting posts since the endpoint last worked back to Ready, so they're sent again with the data from when their step ran.

**Service Bus refuses the post (401).** If the dialog says the token exchange worked but Service Bus refused the post, the federated credential is right, and the error says where to look:
- *Unauthorized access. 'Send' claim(s) are required … Resource: '…'*: the app has no role on the queue the path names. Give the app registration the **Azure Service Bus Data Sender** role on that queue or its namespace. A new role can take a few minutes to apply.
- *Put token failed. status-code: 401*: the path names a queue the app has no role on, typically a different queue than the one the role is on, or one that doesn't exist. Check the endpoint's path first.

The dialog names the missing permission and the queue when Service Bus gives them, and shows the full error so you can copy it.

**What the Value (Subject) is made of.** It looks like `/eid1/c/pub/t/<tenant>/a/<app>/n/svc-ep/e/<environment ID>/h/<hash>`:

| Part | Meaning |
|---|---|
| `eid1`, `c/pub` | Entra ID subject format, public Azure cloud |
| `t/…` | Your tenant ID, encoded |
| `a/qzXoWDkuqUa3l6zM5mM0Rw` | The same for everyone: Dataverse itself |
| `n/svc-ep` | The caller is a service endpoint |
| `e/…` | The Power Platform environment ID |
| `h/…` | A hash Dataverse computes; its input isn't published, so the whole value can't be worked out in advance |

Endpoints in the same environment share everything up to `h/`, but the hash differs for each endpoint, so each endpoint, in each environment, needs its own federated credential. Topics and Event Hubs accept a managed identity too, but posting with one hasn't been tested yet, so the tool only offers it for queues.

**After an environment is copied, restored or reset.** The subject contains the environment ID and a hash, so assume it has changed, even when the endpoint looks the same. Posts then fail with AADSTS700213, and their system jobs wait. To fix it:
1. Check the endpoint's properties: if **Managed Identity** shows none, the identity link was lost. Choose the identity again in **Update Service Endpoint**.
2. Trigger a step, or wait for a waiting job to retry. Then open **Federated Credential Details** and click **Refresh**. It shows the new **Value (Subject)**. Once a resent post succeeds, Dataverse clears the error that held it, so the tool remembers the last value it saw for each endpoint and shows it with that date. After a copy, restore or reset, trust only a value from a new failed post.
3. In Azure, add it as another federated credential (step 4 above, with the real value). Keep the old credential while the original environment still uses it. An app registration holds at most 20 federated credentials, so remove those of environments that no longer exist.
4. Click **Resend Failed Posts** to send the posts that failed in the meantime, or trigger the steps again.

**When the identity changes.** The subject also depends on the managedidentity record the endpoint is linked to. Switching an endpoint to SAS and back to the same identity keeps the subject. Linking a different identity, or one that was deleted and created again with the same app and tenant, gives a new subject. Every endpoint that uses it then needs a new federated credential. Deleting an identity silently unlinks its endpoints. Their posts then fail at once, without retries, with *ManagedIdentityId is not set for auth type 'ManagedIdentity'*. The tool warns about this before the delete, and lists the endpoints that use the identity. The same applies when an endpoint is deleted and created again.
### Custom APIs
[Custom APIs](https://learn.microsoft.com/power-apps/developer/data-platform/custom-api) are your own messages, with a plug-in that does the work and request parameters and response properties that callers use. Microsoft's [Custom API tables](https://learn.microsoft.com/power-apps/developer/data-platform/custom-api-tables) describe each field.
- Create, edit and delete Custom APIs with their request parameters and response properties. A new API goes into an unmanaged solution you pick or create, with the publisher's prefix on its unique name. Fields that Dataverse fixes after creation are read-only, and managed APIs can't be changed or deleted.

![Editing a Custom API](https://raw.githubusercontent.com/imranakram/PluginRegistration/master/docs/images/custom-api-dialog.png)

- The bound table, execute privilege, plug-in assembly and plug-in type are searchable lists. Assemblies show their version, so two with the same name can be told apart. **Reload choices** reads the tables and privileges again, for example after adding a table.
- **View > Display by Custom API** (Ctrl+Shift+C) lists the Custom APIs, with or without steps, and the steps registered on each one beneath it. The **Hide Managed Custom APIs** toolbar button, shown in that view, hides the managed APIs, mostly Microsoft's. It's on by default.

![Display by Custom API](https://raw.githubusercontent.com/imranakram/PluginRegistration/master/docs/images/custom-api-view.png)

- Other plug-ins can register steps on a Custom API's message, private APIs included, as far as the API's **Allowed Custom Processing Step Type** allows. When it's *None*, the message isn't offered. When it's *Async Only*, the step is fixed to asynchronous Post-operation, with a note saying why.
- **Add to Solution** adds an API with all its parameters and properties in one go.

### Finding and housekeeping
- Display the tree by package, assembly, entity, message or Custom API, search it, and filter out managed assemblies or assemblies whose names start with given terms.
- Add components to a [solution](https://learn.microsoft.com/power-apps/maker/data-platform/solutions-overview), check for an unmanaged [active layer](https://learn.microsoft.com/power-platform/alm/solution-layers-alm) and remove it, and show an assembly's, plug-in's or step's dependencies.
- Export assemblies, steps, images, webhooks and service endpoints to CSV or Excel.
- Unregister an assembly with everything registered on it, after a check that it isn't part of a plug-in package.

## Where it comes from

This tool started life as the **Plug-in Registration Tool sample** that Microsoft published with the **Microsoft Dynamics CRM 2011 SDK** in 2010. That sample came with full source code and showed how to use the SDK's registration classes. In 2015 the source was ported to XrmToolBox, and the community has maintained and extended it since: plug-in packages, Custom APIs, managed identities, webhooks and service endpoints have all been added along the way.

Source files that still contain Microsoft's sample code keep the original Microsoft copyright header. Microsoft now ships its own, separately developed Plug-in Registration Tool through the Power Platform CLI ([`pac tool prt`](https://learn.microsoft.com/power-platform/developer/cli/reference/tool)). This project is not affiliated with Microsoft.

## Contributing

Bug reports, ideas and pull requests are welcome through [GitHub Issues](https://github.com/imranakram/PluginRegistration/issues).

The tool is a .NET Framework 4.8 class library. Open `PluginRegistration.sln` in Visual Studio and build. To try a build, close XrmToolBox and copy `Xrm.Sdk.PluginRegistration.dll` from `Xrm.Sdk.PluginRegistration\bin\Debug` to `%APPDATA%\MscrmTools\XrmToolBox\Plugins`.

### Running the tests

The unit tests run without any setup. The integration tests (category `Integration`) register a test plug-in assembly in a real Dataverse environment through the tool's own registration code. They create steps, an image, a webhook, a service endpoint (with a fake Service Bus address, so nothing is ever sent) and a Custom API with a plug-in handler, check that each one loads back and runs, and then unregister everything again. Use a developer or trial environment, never production.

1. Copy `Xrm.Sdk.PluginRegistration.Tests\testbench.example.json` to `testbench.local.json` in the same folder and fill in a client-secret connection string. That file is gitignored. You can also set `PRT_TESTBENCH` (the path to such a file) or `PRT_TESTBENCH_CONNECTION` (the connection string itself). The Custom API tests create temporary solutions under the `publisher` in the file (its unique name, or `PRT_TESTBENCH_PUBLISHER`), or under the default solution's publisher when that is not set or not found.
2. Build the solution and run the tests from Test Explorer, or with `vstest.console.exe Xrm.Sdk.PluginRegistration.Tests.dll /TestCaseFilter:"TestCategory=Integration"`.

Without a configuration the integration tests are skipped, so CI only runs the unit tests.

## License

[MIT](LICENSE). Portions are derived from the Microsoft Dynamics CRM SDK code samples; see the license file for details.
