# Campus Events Management System

CEMS is a server-rendered ASP.NET Core MVC application for the COMP2052 capstone. Visitors can browse events. Participants reserve and release places. Organizers manage their own events and rosters. Administrators manage categories and Organizer access and oversee events across campus.

## Run locally

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0/). From the repository root:

```sh
dotnet restore Cems.slnx
dotnet build Cems.slnx --no-restore
dotnet test Cems.slnx --no-build
Campus__Demo=true dotnet run --project src/Cems
```

Open [http://localhost:3000](http://localhost:3000). In PowerShell, set `$env:Campus__Demo = 'true'` before running the last command without the inline environment assignment.

The application applies the committed EF Core migrations on startup. The default SQLite database and Data Protection keys live in `src/Cems/App_Data`. Set `Campus__DataDirectory` to an absolute writable path to use a different database and key directory. To check for model changes, run `dotnet tool restore` and `dotnet ef migrations has-pending-model-changes --project src/Cems --context CampusDb`. Keep the database and keys on persistent private storage and back them up together.

### Sample accounts

Set `Campus__Demo=true` in Development on a fresh database to populate sample events and these accounts. The password for all four is `CampusDemo!42`. Sample dates are relative to the first run. Use a new data directory to refresh the local demo.

| Email | Role |
|---|---|
| `participant@campus.example` | Participant |
| `organizer@campus.example` | Organizer |
| `organizer2@campus.example` | Organizer with a separate event portfolio |
| `admin@campus.example` | Administrator |

`Volunteer Fair` starts with a single available place. `Climate Forum` is a draft owned by the second organizer. Use a separate browser session or sign out when switching users.

## Deploy free on MonsterASP.NET

MonsterASP.NET's free plan provides a .NET website and hosted SQL Server database. SQLite remains the default for local development. The production deployment passes the hosted SQL Server connection string, so user accounts, events, registrations, and Data Protection keys persist in that database. Use a fresh database for the initial deployment. The sample data from your local SQLite database stays on your computer.

**Deployment URL** · Add your verified public URL here after the CD job succeeds.

1. Create a Free website in the [MonsterASP.NET Control Panel](https://admin.monsterasp.net/). Select .NET 10 and keep the default **32-bit (x86)** app pool. Copy the website's HTTPS address.
2. In **Databases**, create one **Microsoft SQL Server** database. Open its detail page, find **Connection Strings**, and copy the **ASP.NET / ADO.NET** connection string with the database password. Use this value for the GitHub secret named `CEMS_SQL_CONNECTION`. [Database connection guide](https://help.monsterasp.net/databases/mssql/connection-string)
3. In **Websites**, select your website, open **Deploy**, then enable **WebDeploy** in the **Visual Studio access** card. That card shows the **Server**, **Site**, **Login**, and **Password** values. [Web Deploy configuration guide](https://help.monsterasp.net/websites/deploy/visual-studio)
4. In your GitHub repository, open **Settings → Environments → production**. Create the `production` environment if needed. Use **Add environment secret** for secrets and **Add environment variable** for variables. When setting an Administrator password, use at least 10 characters with uppercase and lowercase letters, a digit, and a symbol.

| Kind | Name | Value |
|---|---|---|
| Variable | `CEMS_ORIGIN_URL` | The MonsterASP.NET public HTTPS address, such as `https://my-site.runasp.net`. |
| Variable | `CEMS_ADMIN_EMAIL` | The email for the first Administrator. |
| Secret | `CEMS_ADMIN_PASSWORD` | The first Administrator's password. |
| Secret | `CEMS_SQL_CONNECTION` | The hosted SQL Server connection string, with password. |
| Secret | `SERVER_COMPUTER_NAME` | **Server** from the WebDeploy card, such as `https://site123.example.net:8172`. |
| Secret | `WEBSITE_NAME` | **Site** from the WebDeploy card. |
| Secret | `SERVER_USERNAME` | **Login** from the WebDeploy card. |
| Secret | `SERVER_PASSWORD` | **Password** from the WebDeploy card. |

5. Go to **Actions → CI → Run workflow** and select `main`. When CI passes, **CD** deploys the checked revision using Web Deploy. Follow the new run in **Actions → CD**. The workflow runs both SQLite and SQL Server tests before CD.
6. Open the MonsterASP.NET URL with `/healthz` appended. Expect `ok`. Open the home page, sign in with your Administrator account, and create a participant account for testing. In **Admin → Organizer access**, grant Organizer membership to the account that will publish events. Sign in again with that account and create and publish a future event. Register for the event with a participant account.

After confirming the first Administrator can sign in, remove both `CEMS_ADMIN_EMAIL` and `CEMS_ADMIN_PASSWORD` from the GitHub environment when you no longer need bootstrap. The Administrator account stays in the database. Use the public URL for the capstone demos and update the Deployment URL above.

### Optional Vercel public URL

The MonsterASP.NET address can serve the whole application. To use a Vercel URL, set up a Vercel **Other** project and deploy the `deploy/vercel` folder. From the repository root, use Node.js 24 to generate its rewrite configuration. On Windows PowerShell:

```powershell
$env:CEMS_ORIGIN_URL = "https://your-site.runasp.net"
node deploy/vercel/configure.mjs
cd deploy/vercel
npx --yes vercel@69.0.0 deploy --prod
```

On macOS or Linux, replace the first line with `export CEMS_ORIGIN_URL="https://your-site.runasp.net"`. Use the current directory as the Vercel project root and sign in if prompted. Verify that `/healthz`, sign-in, and registration all work through the Vercel URL. The browser should stay on that hostname.

To add Vercel to the GitHub CD job, set these additional values in the same GitHub `production` environment. Leave `CEMS_PUBLIC_URL` unset to deploy only to MonsterASP.NET.

| Kind | Name | Value |
|---|---|---|
| Variable | `CEMS_PUBLIC_URL` | The Vercel production URL, for example `https://campus-events.vercel.app`. |
| Variable | `VERCEL_ORG_ID` | Vercel account or team ID. |
| Variable | `VERCEL_PROJECT_ID` | Vercel project ID. |
| Secret | `VERCEL_TOKEN` | Vercel token allowed to deploy to this project. |

## Design and verification

- `EventsController` and the catalog view query upcoming Published events in the database, with title/location search, category filters, stable date/ID ordering and bounded pagination.
- `AccountController` uses ASP.NET Core Identity for accounts, passwords and sign-in. The cookie is checked against the user’s security stamp on each authenticated request.
- `EventWorkflows` runs registration and lifecycle mutations in immediate SQLite transactions. SQL Server uses a transaction-owned application lock for the same write boundary. The lock protects the availability calculation, duplicate check, insert and commit as one operation. The composite registration primary key provides a second duplicate guard.
- `OrganizerController` scopes event mutations to the owner and enforces capacity after existing registrations. Its roster allows cross-owner reads for an Organizer who also has Administrator membership. Ordinary Organizers requesting foreign drafts receive HTTP 404.
- `AdminController` manages categories, organizer access, and cross-owner oversight. `RTM.MD` maps the SRS to implementation and verification.

The capstone’s public GitHub link, incremental lesson history, live Actions/deployment evidence, and two student-recorded videos are separate submission items. The SRS calls for instructor approval of the hosting environment. Confirm that your instructor accepts the hosting provider and public URL for your submission.

Campus, workshop, performance, community, academic, and sports photography is from [Unsplash](https://unsplash.com/license). Font notices are included in `wwwroot/fonts`.
