# PaySplit

**Your salary, split the moment it lands.**

PaySplit gives every user their own bank account number. When salary arrives in that account, PaySplit splits it by the user's own rules. Some goes to savings wallets, and some goes straight to people's bank accounts: rent, family, bills.

No more moving money by hand on payday.

> This is a sandbox build. It uses Monnify and Dojah test environments, so no real money moves.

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

## Tech

| Part | Stack |
|---|---|
| Backend | ASP.NET Core (.NET 10), EF Core with SQLite, ASP.NET Identity + JWT, MailKit (SMTP), QuestPDF |
| Front end | React 19, TypeScript, Vite, Tailwind CSS v4, TanStack Query, React Router |
| Payments | Monnify: reserved accounts, transfers, name lookup, webhooks |
| KYC | Dojah: NIN / BVN lookup, optional selfie liveness |
| Background jobs | Transfers, payday scheduler, webhook processing, email outbox |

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

Full details and troubleshooting: **[RUN-GUIDE.md](RUN-GUIDE.md)**.

---

## Email

Emails start in **Log** mode: they're printed in the API terminal and not sent. To send real emails, add this to `appsettings.Local.json` (any SMTP provider works: ZeptoMail, Brevo, Gmail and others):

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

Port 587 uses TLS, and port 465 uses SSL. Check it from admin → Settings → System Health → **Send test email**.

---

## Deploy

| Part | Host | Root directory |
|---|---|---|
| Front end | Vercel | `paysplit-web` |
| Backend | Render (Docker) or any host that runs containers | `paysplit-backend` |

- **Front end:** Vite preset, build `npm run build`, output `dist`. `vercel.json` sends `/api/*` to the backend, so the browser talks to one site only.
- **Backend:** set every setting as an environment variable. A double underscore means "inside": `Monnify__ApiKey`, `Email__SmtpHost`, `Jwt__SigningKey` and so on. Set `ASPNETCORE_ENVIRONMENT=Production`, and set `App__FrontendUrl` and `App__AllowedOrigins__0` to your Vercel address.
- **Data:** SQLite needs a persistent disk mounted at `/app/data`, or a move to PostgreSQL.
- **Monnify:** set the webhook URL to `https://<your-api>/api/webhooks/monnify`.
- **Demo mode:** set `Dev__AllowSimulatedPayIns=true` to keep **Send test salary** and the admin **Pay salary** shortcut working online. They only work while `Monnify:BaseUrl` is the sandbox, so they can never touch real money. Remove the setting before going live with real money.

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

- Keys and passwords live only in `appsettings.Local.json` (local) or environment variables (online). Neither is committed.
- ID numbers are encrypted, kept only until the salary account is created, then wiped. They're masked everywhere in the app.
- Sessions use short-lived tokens with a secure, http-only refresh cookie. A password change signs out every session.
- Webhooks are checked against Monnify before any money moves.
- Admins can look, freeze and fix, but they can't move a user's money. Every admin action is audited.

---

## Screenshots

| Sign in | Create account |
|---|---|
| ![Sign in](screenshots/login.png) | ![Create account](screenshots/register.png) |
