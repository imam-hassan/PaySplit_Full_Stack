# PaySplit: tools and why I chose them

PaySplit moves money. So every choice below was judged on four things, in this order:

1. **Correctness.** No naira lost, created or sent twice.
2. **Safety.** Secrets and personal data protected.
3. **Speed to build.** One developer, a short deadline.
4. **Cost.** Everything had to run free.

---

## At a glance

| Area | Choice | Why, in one line |
|---|---|---|
| Backend language | C# on .NET 10 | Strong types and precise money maths, with a mature web stack |
| Web framework | ASP.NET Core | Built-in auth, background workers and validation |
| Data access | Entity Framework Core | Transactions and unique keys keep the ledger safe |
| Database (online) | PostgreSQL on Supabase | Real concurrent writes, backups and a free plan that stays awake |
| Database (local) | SQLite | Zero setup on a laptop |
| Auth | ASP.NET Identity + JWT | Proven password hashing, email codes and lockout, not hand-rolled |
| Front end | React 19 + TypeScript + Vite | Fast to build, typed end to end, quick builds |
| Styling | Tailwind CSS v4 | Matching the Figma pixel by pixel without a CSS file per screen |
| Server data | TanStack Query | Caching, refetching and loading states without boilerplate |
| Payments | Monnify (sandbox) | Nigerian reserved accounts, transfers, name lookup and webhooks |
| KYC | Dojah (sandbox) | NIN and BVN lookup for Nigeria, with optional selfie liveness |
| Email | ZeptoMail (SMTP and HTTPS API) | Made for app emails such as codes and alerts |
| Front-end host | Vercel | Free, fast, and deploys on every push |
| API host | Render (Docker) | Free plan that runs a .NET container |
| Design | Figma | The source of truth for every screen |
| AI | Claude (Anthropic) | Pair programmer for code, design matching, debugging and deployment |

---

## Backend

### C# and .NET 10
- **Money must be exact.** All amounts are stored as whole kobo in `long` integers, so there's no floating-point rounding. C#'s strong typing catches mistakes, like mixing naira and kobo, before the code runs.
- **One process does everything.** ASP.NET Core runs the API **and** the background workers together: transfers, the payday scheduler, webhook processing and the email outbox. There's no extra queue service to host or pay for.
- **Long-term support.** .NET 10 is the current LTS release.

### ASP.NET Core
- **Security built in:** authentication, authorisation policies, rate limiting and request validation.
- **Options validation at startup:** the app refuses to start if a required key (Monnify, Dojah, JWT) is missing. This turns configuration mistakes into a clear message instead of a hidden bug.
- **OpenAPI + Scalar** give interactive API docs at `/scalar` for testing.

### Entity Framework Core
- **Transactions:** a split writes several ledger entries that must all succeed or all fail.
- **Unique keys for idempotency:** a webhook that arrives twice, or a double-clicked "Split now", can't pay out twice. The database rejects the duplicate.
- **Concurrency tokens** on balances stop two writers from overwriting each other.
- **One codebase, two databases:** the same code runs on SQLite locally and PostgreSQL online.

### Databases: PostgreSQL (Supabase) online, SQLite locally
- **Why not SQLite online?** It allows one writer at a time, and it's a file. Free hosts wipe their disks on restart, so data and encryption keys would vanish.
- **Why PostgreSQL?** Many writers at once (the API plus four background workers), row-level locking, and managed backups.
- **Why Supabase over Neon?** PaySplit's workers check the database every few seconds, all day. Neon's free plan counts compute hours, and that load would hit the monthly limit mid-month. Supabase's free plan only pauses after a week of **no** activity, so constant activity keeps it running.
- **What else changed:** encryption keys are stored in the database (they survive redeploys), text search is case-insensitive on both databases, and tables are created safely next to Supabase's own tables.
- **Why still SQLite locally?** Anyone can clone and run the project with no database to install.

### ASP.NET Identity + JWT
- Password hashing, email confirmation codes, lockout after failed tries and security stamps are all built and tested by Microsoft. I didn't write my own crypto.
- Short-lived access tokens, plus a refresh token in a secure, http-only cookie. A password change signs out every session.

### Other backend libraries
- **MailKit:** a reliable SMTP client.
- **QuestPDF:** PDF receipts and statements, written in C# with no browser needed.
- **xUnit:** unit tests for the split calculator and the ledger, the two places where a bug costs money.

---

## Front end

### React 19 + TypeScript + Vite
- **TypeScript** types mirror the API's responses, so a renamed field breaks the build instead of a page.
- **Vite** gives instant reloads and a small production build.
- **React** is the most widely known UI library, which makes the code easy for reviewers to read.

### Tailwind CSS v4
- The brief was to match the Figma **exactly**. Utility classes let me copy spacing, colours and sizes straight from the design onto each element.

### TanStack Query
- Handles loading, errors, caching and refreshing after every change. For example, after a split runs, the balances, history and notifications update together.

### React Router, lucide-react, Recharts
- **React Router** for pages and guarded routes: unverified users go to the email check, and admins get a separate area.
- **lucide-react** for clean, consistent icons.
- **Recharts** for the dashboard charts.

---

## Services and sandboxes

### Monnify (sandbox)
- Gives each user a **reserved account**: a real Nigerian bank account number that salary can be paid into.
- **Transfers** to beneficiaries, **account name lookup** before saving a beneficiary, and **webhooks** when money arrives or leaves.
- **Sandbox:** no real money moves, and there's a bank simulator for testing.
- **Lesson learned:** Monnify asks for an emailed OTP on every API transfer by default. Automated payouts need that OTP turned off by Monnify support.

### Dojah (sandbox)
- **NIN and BVN lookup** for Nigerian KYC, plus selfie liveness when switched on.
- KYC is **NIN-only** for this demo (`RequireLiveness=false`). Liveness can be switched back on without code changes.

### ZeptoMail
- Built for transactional email (codes, alerts), with good inbox placement.
- **Two delivery modes:** SMTP for local use, and the **HTTPS API** online. Render's free plan blocks SMTP ports, so the API mode sends over port 443 instead.
- A **Log** mode prints emails to the console for local testing.

### Demo mode
- "Send test salary" and the admin "Pay salary" button run the **real** ledger and split code without a bank transfer.
- They only work when `Dev:AllowSimulatedPayIns=true` **and** Monnify is the sandbox. So they can never create money in a live system.

---

## Hosting (all free)

### Vercel: front end
- Builds the React app on every push to GitHub.
- A rewrite sends `/api/*` to the backend, so the browser only talks to one site. That avoids CORS issues and blocked third-party cookies.

### Render: API (Docker)
- Runs the .NET API from the repo's `Dockerfile` on a free plan.
- **Trade-offs:** it sleeps after about 15 minutes idle (the first request is slow), it blocks SMTP (hence the ZeptoMail API), and it has no fixed IP (needed later for Monnify live).

### Supabase: database
- Free managed Postgres with backups, used only as a database. PaySplit's own API handles auth and storage, and the Data API is off, so only the backend can reach the tables.

---

## Tools I worked with

| Tool | Used for |
|---|---|
| **Figma** | The design for every user and admin screen |
| **GitHub** | Code hosting. Vercel and Render deploy from it |
| **VS Code** | Editing and TypeScript checks |
| **Postman** | Testing every API request in order (collection in `postman/`) |
| **Docker** | Packaging the API for Render |
| **Claude (Anthropic)** | AI pair programmer (see below) |

### How I used AI
I used **Claude** as a pair programmer throughout. It helped with:
- Writing and refactoring backend and front-end code.
- Matching each screen to its Figma design. It worked in a cloud sandbox, where it type-checked the code and rendered screenshots to compare against the designs.
- Debugging, for example the Dojah key errors, the Monnify API version change and the Render build path.
- Planning the deployment and choosing the database.
- Spotting security problems, such as keys committed to the repo, which were then rotated.

I ran, tested and checked every change on my own machine and on the live deployment, and made the final call on each decision.

---

## What I'd change for real money
- **Paid hosting** with a fixed IP (Monnify live needs it) and no sleeping.
- **EF Core migrations** instead of creating tables on first run.
- **Monnify live keys,** with transfer OTP disabled and the IP whitelisted.
- **Mobile layouts** for every screen.
- **Monitoring and alerts** for failed transfers and webhooks.
