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

The application applies the committed EF Core migrations on startup. The default SQLite database and Data Protection keys live in `src/Cems/App_Data`. Set `Campus__DataDirectory` to an absolute writable path to use a different database and key directory. To check for model changes, run `dotnet tool restore` and `dotnet ef migrations has-pending-model-changes --project src/Cems`. Keep the database and keys on persistent private storage and back them up together.

### Sample accounts

Set `Campus__Demo=true` in Development on a fresh database to populate sample events and these accounts. The password for all four is `CampusDemo!42`. Sample dates are relative to the first run. Use a new data directory to refresh the local demo.

| Email | Role |
|---|---|
| `participant@campus.example` | Participant |
| `organizer@campus.example` | Organizer |
| `organizer2@campus.example` | Organizer with a separate event portfolio |
| `admin@campus.example` | Administrator |

`Volunteer Fair` starts with a single available place. `Climate Forum` is a draft owned by the second organizer. Use a separate browser session or sign out when switching users.

## Deploy with Vercel

Vercel serves the public URL and rewrites requests to the HTTPS origin that runs ASP.NET Core. The included Render blueprint is one way to host the Docker container and its persistent SQLite disk. Vercel rewrites carry the browser through the existing MVC workflows, including forms, cookies, and same-site redirects. The origin stores the database and Data Protection keys on the disk. Run one origin instance with a local physical disk for SQLite write serialization.

**Deployment URL** · Add the verified Vercel production URL here once the release is live.

1. Push the source to your GitHub repository with `main` as the default branch. In Render, create a Blueprint from the repository using `render.yaml`. It specifies a paid web service with a 1 GB disk. The origin must be reachable from Vercel over HTTPS.
2. In Render, supply a fresh `Campus__AdminEmail` and strong `Campus__AdminPassword` as secret environment values. On first boot the app creates that Administrator if the email is unused. After verifying the account, remove the bootstrap password setting. In production, use Admin → Organizer access to grant Organizer to real accounts. A role change takes effect on the user’s next request and they sign in again.
3. Wait for `https://<your-render-service>.onrender.com/healthz` to return `ok`. The blueprint enables ASP.NET Core forwarded headers for Render’s HTTPS ingress. On another host, keep public HTTPS enabled and set forwarded-protocol handling according to its ingress configuration. Persist `/var/lib/cems` (or set `Campus__DataDirectory` to your persistent volume).
4. Create or use a Vercel project with framework preset **Other**, root directory `.`, output directory `public` (defined in the generated configuration), and an empty build command. Deploy the `deploy/vercel` folder as the project source. Use CLI or Actions deployments for this project so they include the generated rewrites.

For a manual Vercel release, run the following with Node.js 24 from the repository root. Use the CLI to link the folder to your Vercel project when prompted.

```sh
CEMS_ORIGIN_URL=https://your-origin.onrender.com node deploy/vercel/configure.mjs
cd deploy/vercel
npx --yes vercel@69.0.0 deploy --prod
```

Verify the Vercel URL itself serves `/healthz`, `/Events`, and `/Account/Login`. Through that URL, create a participant, sign in, and register for a test event. Confirm that the browser stays on the Vercel host throughout and that the registration persists after a restart.

### GitHub Actions

`CI` restores, builds, and tests for pull requests, pushes to `main`, and manual runs. `CD` runs after a successful trusted `main` CI run. It asks Render to release the tested commit, waits for health, deploys the Vercel configuration, then checks the public endpoint.

Create a GitHub Actions environment named `production` and enter the following values there. Use the Vercel team/project that owns the intended production domain.

| Kind | Name | Value |
|---|---|---|
| Variable | `CEMS_ORIGIN_URL` | Render HTTPS origin, with no path |
| Variable | `CEMS_PUBLIC_URL` | Vercel production URL, with no path |
| Variable | `RENDER_SERVICE_ID` | Render Docker web service ID |
| Variable | `VERCEL_ORG_ID` | Vercel account or team ID |
| Variable | `VERCEL_PROJECT_ID` | Vercel project ID |
| Secret | `RENDER_API_KEY` | Render API credential with deploy access |
| Secret | `VERCEL_TOKEN` | Vercel token with deploy access |

## Design and verification

- `EventsController` and the catalog view query upcoming Published events in the database, with title/location search, category filters, stable date/ID ordering and bounded pagination.
- `AccountController` uses ASP.NET Core Identity for accounts, passwords and sign-in. The cookie is checked against the user’s security stamp on each authenticated request.
- `EventWorkflows` runs registration and lifecycle mutations in immediate SQLite transactions. The write lock protects the availability calculation, duplicate check, insert and commit as one operation. The composite registration primary key provides a second duplicate guard.
- `OrganizerController` scopes event mutations to the owner and enforces capacity after existing registrations. Its roster allows cross-owner reads for an Organizer who also has Administrator membership. Ordinary Organizers requesting foreign drafts receive HTTP 404.
- `AdminController` manages categories, organizer access, and cross-owner oversight. `RTM.MD` maps the SRS to implementation and verification.

The capstone’s public GitHub link, incremental lesson history, live Actions/deployment evidence, and two student-recorded videos are separate submission items. The SRS calls for instructor approval of the hosting environment. Confirm that your instructor accepts the Render origin and Vercel public URL for your submission.

Campus, workshop, performance, community, academic, and sports photography is from [Unsplash](https://unsplash.com/license). Font notices are included in `wwwroot/fonts`.
