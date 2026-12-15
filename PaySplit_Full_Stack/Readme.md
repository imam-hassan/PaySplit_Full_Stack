# PaySplit

**Your salary, split the moment it lands.**

PaySplit gives every user their own bank account number. When salary arrives in that account, PaySplit splits it by the user's own rules. Some goes to savings wallets, and some goes straight to people's bank accounts: rent, family, bills.

No more moving money by hand on payday.

> This is a sandbox build. It uses Monnify and Dojah test environments, so no real money moves.

- **Demo video, part 1:** [Watch on Loom](https://www.loom.com/share/1de32f6f81804b439934df2035c8057e)
- **Demo video, part 2:** [Watch on Loom](https://www.loom.com/share/17505fc56ca94e0cb1e336c8232ba96d)
- **Live demo:** [paysplit-lac.vercel.app](https://paysplit-lac.vercel.app) (best on a laptop or desktop)
- **API health:** [paysplit-full-stack-1.onrender.com/health](https://paysplit-full-stack-1.onrender.com/health)

> The API runs on Render's free plan and sleeps after about 15 minutes without visitors. The first request after that can take 30 to 50 seconds. Then it's fast.

---

## What it does

**For users**
- **Sign up** with email and password, confirmed with a 6-digit email code.
- **KYC** with NIN or BVN through Dojah. A live selfie check can be switched on.
- **A personal salary account**, a Monnify reserved account created after KYC.
- **Savings wallets** with goals, progress bars and history.
- **Beneficiaries**: bank accounts checked by name before saving.
- **Split rules**: a fixed amount or a percentage, to a wallet or a beneficiary, in priority order.
- **Automatic or manual splits**: split as soon as salary lands, on payday, or by pressing **Split now**.
- **Transactions and statements**: search, filters, PDF receipts and CSV export.
- **Notifications** in the app and by email, with per-user email settings.
- **Profile**: photo, personal details, password change.

**For admins**
- **Overview**: users, KYC rate, money received, recent salary payments.
- **Manage Users**: every employee, with KYC, salary account, pay day and a **Pay salary** button.
- **Employee details**: their transactions, split rules, wallets, beneficiaries, and profile and KYC checklist.
- **Freeze or unfreeze accounts**, and remove a beneficiary. Every admin action is written to an audit log.
- **System tools**: ledger health check, webhook log and retry, stuck-transfer review, and an SMTP **Send test email** button.

---

## How it works

```
Salary paid in ──► User's PaySplit account (Monnify reserved account)
                         │
                         ▼   webhook, "Check for new payments", or payday job
                   Split engine (the user's rules, in priority order)
                         │
          ┌──────────────┴──────────────┐
          ▼                             ▼
   Savings wallets               Bank transfers to beneficiaries
   (instant, in the ledger)      (Monnify disbursements, retried if needed)
```

- **The ledger** is double-entry, and money is stored in kobo, so every naira is accounted for. An admin check proves all balances add up.
- **Each payment is split once only**, even if a webhook arrives twice or someone presses Split now twice.
- **Failed transfers** are retried. If they still fail, the money goes back to the user.

---

## Our approach

**The problem:** salary lands once a month, then people move it by hand to savings, rent and family. That's slow, easy to forget and easy to get wrong.

**The idea:** give each user their own account number. Money paid into it is split straight away, by rules the user sets once.

**How I built it:**
- **Money first.** A double-entry ledger in kobo, where every movement has two sides and the totals always balance. Admins can run a check that proves it.
- **Safe by design.** Each payment is split once only, even with duplicate webhooks or double clicks. Failed transfers are retried, then refunded. Admins can look and freeze, but they can't move a user's money.
- **Real integrations, sandboxed.** Real Monnify accounts and transfers, real Dojah KYC, and real email, all in test mode.
- **Design-led.** Every screen was matched to the Figma design, for users and admins.
- **Free to run.** Vercel, Render and Supabase free plans, with the limits listed below.
- **Testable without a bank.** Demo mode runs the real split engine on a pretend salary, sandbox only.

Why I picked each tool: **[TOOL-CHOICES.md](TOOL-CHOICES.md)**.

---

## Tech

| Part | Stack |
|---|---|
| Backend | ASP.NET Core (.NET 10), EF Core, ASP.NET Identity + JWT, MailKit (SMTP), QuestPDF |
| Database | PostgreSQL (Supabase) online; SQLite on your computer when no Postgres is set |
| Front end | React 19, TypeScript, Vite, Tailwind CSS v4, TanStack Query, React Router |
| Payments | Monnify: reserved accounts, transfers, name lookup, webhooks |
| KYC | Dojah: NIN / BVN lookup, optional selfie liveness |
| Background jobs | Transfers, payday scheduler, webhook processing, email outbox |
| Hosting | Vercel (front end), Render with Docker (API), Supabase (database) |

---

## Folders

```
paysplit-backend/     ASP.NET Core API (port 5080). Has its own README and a Dockerfile.
  src/PaySplit.Api/
  tests/PaySplit.Tests/
paysplit-web/         React front end (port 5173). Has its own README.
postman/              Postman collection with every API request, in test order.
screenshots/
RUN-GUIDE.md          Full step-by-step setup and troubleshooting.
```

---

## Run it on your computer

You need the **.NET 10 SDK** and **Node.js 20+**.
You also need free sandbox accounts at **Monnify** and **Dojah**.

**1. Add your keys.** Create `paysplit-backend/src/PaySplit.Api/appsettings.Local.json`. This file is git-ignored, so never commit it.

```json
{
  "Monnify": {
    "ApiKey": "MK_TEST_...",
    "SecretKey": "...",
    "ContractCode": "...",
    "WalletAccountNumber": "..."
  },
  "Dojah": {
    "AppId": "...",
    "SecretKey": "test_sk_..."
  },
  "Admin": {
    "Email": "admin@example.com",
    "Password": "<choose a strong password>"
  }
}
```

**2. Start the API** (terminal 1)
```bash
cd paysplit-backend/src/PaySplit.Api
dotnet run --launch-profile http
```
Wait for `Now listening on: http://localhost:5080`. API docs are at http://localhost:5080/scalar.

**3. Start the web app** (terminal 2)
```bash
cd paysplit-web
npm install
npm run dev
```
Open http://localhost:5173.

**4. Try it**
1. Click **Get Started** and create an account.
2. Enter the 6-digit code. In `Log` email mode, it's printed in terminal 1.
3. Do KYC with test NIN `70123456789` (or BVN `22222222222`).
4. Add a wallet and a beneficiary, then create split rules.
5. On the Dashboard, open **View Account Details** and use **Send test salary** (demo mode, sandbox only). Or send money from the Monnify simulator, then click **Check for new payments**.

**Admin:** http://localhost:5173/admin/login, with the admin email and password from your `appsettings.Local.json`.

**Use Postgres locally (optional).** By default the API uses a SQLite file in `data/`. To use Postgres (e.g. Supabase) instead, add this to `appsettings.Local.json`:

```json
"ConnectionStrings": {
  "Postgres": "Host=...pooler.supabase.com;Port=5432;Database=postgres;Username=postgres.<project-ref>;Password=<password>"
}
```

The tables are created on the first run. Both `Host=...` and `postgresql://...` formats work. With Supabase, use the **Session pooler** string (port 5432).

Full details and troubleshooting: **[RUN-GUIDE.md](RUN-GUIDE.md)**.

---

## Email

PaySplit has three email modes, set with `Email:Mode`:

| Mode | What it does | Use it when |
|---|---|---|
| `Log` (default) | Prints every email, including sign-up codes, in the API console. Nothing is sent | Local testing, or as a stop-gap online |
| `Smtp` | Sends through any SMTP server (ZeptoMail, Brevo, Gmail and others) | On your computer, or a host that allows SMTP |
| `ZeptoMailApi` | Sends through ZeptoMail's HTTPS API (port 443) | Hosts that block SMTP, such as **Render's free plan** |

**SMTP** (e.g. in `appsettings.Local.json`):

```json
"Email": {
  "Mode": "Smtp",
  "FromEmail": "noreply@your-domain.com",
  "FromName": "PaySplit",
  "SmtpHost": "smtp.your-provider.com",
  "SmtpPort": 587,
  "SmtpUser": "...",
  "SmtpPassword": "...",
  "SmtpUseStartTls": true
}
```

Port 587 uses TLS, and port 465 uses SSL. For Gmail, use `smtp.gmail.com` and a Google **App Password**, not your normal password.

**ZeptoMail API** (online on Render's free plan):

```
Email__Mode=ZeptoMailApi
Email__ApiToken=<Send Mail Token: ZeptoMail → Mail Agents → SMTP/API → API>
Email__FromEmail=noreply@<your verified domain>
Email__FromName=PaySplit
```

The token works with or without its `Zoho-enczapikey` prefix. The sender address must use a domain verified in ZeptoMail.

Emails are queued and retried up to 8 times, so a short outage loses nothing. Check your settings from admin → Settings → System Health → **Send test email**. If a send fails, the API log shows the mail server's reason.

> **Why emails can work locally but not online:** Render's free plan blocks outgoing SMTP (ports 25, 465 and 587). Use `ZeptoMailApi`, or a paid Render plan with `Smtp`.

---

## Deploy

PaySplit runs on three free services. The repo holds both apps; each host builds only its own folder.

```
Browser ──► Vercel (React)  ──/api/*──►  Render (.NET API, Docker)  ──►  Supabase (Postgres)
                                                ▲
                              Monnify webhooks ─┘
```

### Front end: Vercel

| Setting | Value |
|---|---|
| Root Directory | `PaySplit_Full_Stack/paysplit-web` |
| Framework | Vite (build `npm run build`, output `dist`) |
| Environment variables | none |

`paysplit-web/vercel.json` sends every `/api/*` request to the Render API, so the browser talks to one site only (no CORS or third-party cookie problems), and serves `index.html` for page refreshes.

### API: Render

| Setting | Value |
|---|---|
| Runtime | Docker |
| Dockerfile Path | `PaySplit_Full_Stack/paysplit-backend/Dockerfile` |
| Docker Build Context | `PaySplit_Full_Stack/paysplit-backend` |
| Health Check Path | `/health` |

Set these environment variables. A double underscore means "inside", so `Email__SmtpHost` is `SmtpHost` inside `Email`:

```
ASPNETCORE_ENVIRONMENT=Production
PORT=8080
App__FrontendUrl=https://<your-app>.vercel.app
App__AllowedOrigins__0=https://<your-app>.vercel.app
ConnectionStrings__Postgres=<Supabase session pooler string>
Jwt__SigningKey=<random, openssl rand -base64 48>
Security__PiiHashKey=<random, openssl rand -base64 48>
Monnify__ApiKey=  Monnify__SecretKey=  Monnify__ContractCode=  Monnify__WalletAccountNumber=
Dojah__AppId=  Dojah__SecretKey=  Dojah__RequireLiveness=false
Email__Mode=ZeptoMailApi  Email__ApiToken=  Email__FromEmail=  Email__FromName=PaySplit
Admin__Email=  Admin__Password=
Dev__AllowSimulatedPayIns=true
```

Never change `Jwt__SigningKey` or `Security__PiiHashKey` after going live: sessions and encrypted data depend on them.

### Database: Supabase

- Create a free project and copy the **Session pooler** connection string (port 5432). The direct connection is IPv6-only and often fails from hosts.
- PaySplit creates its tables on first start. Encryption keys are stored in the database too, so restarts and redeploys lose nothing.
- Turn the **Data API** off (or don't expose `public`): only the PaySplit API should reach the tables.
- Free projects pause after a week with no activity. The API's background jobs keep it active while the API runs.

### Monnify

- Set both webhook URLs (transactions and disbursements) to `https://<your-api>.onrender.com/api/webhooks/monnify`.
- Turn on **Settings → Preferences → Enable Disbursements to third party accounts**.
- **Transfer OTP:** Monnify requires an emailed OTP for every API transfer by default, in sandbox and live. PaySplit pays beneficiaries automatically, so those transfers wait on "Awaiting OTP" until you ask **integration-support@monnify.com** to disable OTP for API disbursements. Wallet splits are not affected.
- Going live with real money also needs a fixed server IP for Monnify's whitelist. Render's free plan doesn't provide one.

### Demo mode

`Dev__AllowSimulatedPayIns=true` keeps **Send test salary** (user Dashboard) and **Pay salary** (admin) working online. They only work while Monnify is the sandbox, so they can never create money in a live system. Remove the setting before using real money.

---

## Known limits of the free setup

| What you notice | Why | Fix |
|---|---|---|
| The first request after a quiet spell takes 30 to 50 seconds | Render's free plan sleeps after about 15 minutes with no visitors | Wait and retry, or use a paid plan |
| Emails work locally but not online | Render's free plan blocks SMTP ports | `Email__Mode=ZeptoMailApi` (or a paid plan) |
| Beneficiary transfers stay on "Awaiting OTP" | Monnify's transfer OTP is on | Ask Monnify to disable OTP for API disbursements |
| The database is paused | Supabase pauses free projects after a week with no activity | Click **Resume** in Supabase. Data is kept |

---

## Tests and checks

```bash
cd paysplit-web && npm run typecheck                          # front-end types
cd paysplit-web && npm run build                              # production build
cd paysplit-backend/tests/PaySplit.Tests && dotnet test       # backend unit tests
```

The Postman collection in `postman/` runs every API request in order. Tokens and IDs are saved for you.

---

## Security notes

- Keys and passwords live only in `appsettings.Local.json` (local) or the host's environment variables (online). Neither is committed. `appsettings.json` holds empty values only.
- The database connection uses SSL, and its password lives only in Render's environment.
- ID numbers are encrypted, kept only until the salary account is created, then wiped. They're masked everywhere in the app.
- Sessions use short-lived tokens with a secure, http-only refresh cookie. A password change signs out every session.
- Webhooks are checked against Monnify before any money moves.
- Admins can look, freeze and fix, but they can't move a user's money. Every admin action is audited.

---

## Screenshots

| Sign in | Create account |
|---|---|
| ![Sign in](screenshots/login.png) | ![Create account](screenshots/register.png) |