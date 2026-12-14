# PaySplit: how to run the backend and front end

This guide takes you from a fresh download to a working PaySplit on your computer: sign up, KYC, rules, a salary split, and the admin area.

---

## 1. What you need (install once)

| Tool | Version | Check it with | Get it |
|---|---|---|---|
| .NET SDK | **10.x** | `dotnet --list-sdks` | dotnet.microsoft.com/download |
| Node.js | **20 or newer** (LTS) | `node -v` | nodejs.org |
| npm | comes with Node | `npm -v` | n/a |
| A browser with a camera | Chrome, Edge or Firefox | n/a | n/a |
| Postman (optional) | any | n/a | postman.com |

You also need **sandbox accounts** (both free):
- **Monnify** (app.monnify.com): API key, secret key, contract code, wallet account number.
- **Dojah** (app.dojah.io): App ID and sandbox secret key.

---

## 2. The folders

```
PaySplit_Full_Stack/
  paysplit-backend/              ASP.NET Core API (port 5080)
    src/PaySplit.Api/
      appsettings.json           defaults. Safe to commit, no keys
      appsettings.Local.json     YOUR keys. Git-ignored, never deployed
      data/                      created on first run: database + encryption keys
    tests/PaySplit.Tests/        unit tests
  paysplit-web/                  React + Vite front end (port 5173)
  postman/                       API test collection
  screenshots/
```

---

## 3. Set up the backend (once)

### 3.1 Your keys
Open `paysplit-backend/src/PaySplit.Api/appsettings.Local.json` and check every value:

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

- **Dojah AppId:** copy it from Dojah → Developers → Configuration. It is *not* your Monnify wallet number.
- **Admin:** this account is created automatically on startup. The password needs 8+ characters with an uppercase letter, a lowercase letter and a number.
- You don't need to set JWT or PII keys in development. `appsettings.Development.json` already has development-only ones.
- **Email** stays in `Log` mode: emails (including the 6-digit code) are printed in the API terminal.

### 3.2 Monnify dashboard checklist
1. Make sure you're in **Sandbox** mode.
2. Settings → Preferences → turn on **Enable Disbursements to third party accounts**.
3. Ask Monnify support to **turn off MFA/OTP for transfers** on your sandbox account. Without this, transfers wait in "Awaiting OTP".
4. (Optional) Webhook URL: see section 9.

### 3.3 Upgrading from an older version?
The database layout has changed. Delete the old database once (keep the `keys` folder):

```bash
cd paysplit-backend/src/PaySplit.Api
rm -f data/paysplit.db data/paysplit.db-shm data/paysplit.db-wal
```
On Windows PowerShell: `Remove-Item data\paysplit.db*`

---

## 4. Start the backend

Open **terminal 1**:

```bash
cd PaySplit_Full_Stack/paysplit-backend/src/PaySplit.Api
dotnet run --launch-profile http
```

The first run downloads packages, so it takes a minute or two. When it's ready you'll see:
```
Now listening on: http://localhost:5080
```

Check it:
- http://localhost:5080/health should show **Healthy**.
- http://localhost:5080/scalar shows interactive API docs for every endpoint.

**Leave this terminal open.** Your 6-digit email codes appear here.

> Tip: to save everything the API prints to a file, run
> `dotnet run --launch-profile http 2>&1 | tee api.log`

---

## 5. Start the front end

Open **terminal 2**:

```bash
cd PaySplit_Full_Stack/paysplit-web
npm install          # first time only, and after updates
npm run dev
```

You'll see `Local: http://localhost:5173/`. Open it in your browser.

The front end forwards every `/api/...` request to the backend on port 5080 (set up in `vite.config.ts`). You don't need a `.env` file in development. **Both terminals must stay running.**

---

## 6. First run: test the whole user journey

| # | Where | What to do | What you should see |
|---|---|---|---|
| 1 | http://localhost:5173 | Click **Get Started** | "Create an account" modal |
| 2 | Create an account | Fill in the names, your email and a password; tick the terms; click **Confirm** | "Please check your email" with 6 boxes |
| 3 | **Terminal 1** | Find `EMAIL (not sent…) … 123456 is your PaySplit code` | The code is in that line |
| 4 | Check your email | Type or paste the code | It checks automatically, then shows "Welcome to PaySplit" |
| 5 | Welcome | Click **Continue to KYC** | "Complete KYC", step 1 |
| 6 | Profile Basics | Country: Nigeria; enter a phone number; **Continue** | Step 2 |
| 7 | Identity Verification | BVN `22222222222` (or NIN `70123456789`); **Continue** | Step 3 |
| 8 | Biometrics Liveness | **Open camera**, **Take selfie** (or **Upload photo**); **Verify my identity** | "Identity Approved", with your salary account number |
| 9 | Destination | **Create Wallet** (e.g. "Emergency Buffer", target ₦1,500,000) | A wallet card |
| 10 | Destination → Beneficiary | **Add Beneficiary**: pick a bank, enter a 10-digit account number | The real account name appears; save |
| 11 | Your name (top right) → Profile & settings | Set **Monthly salary baseline** (e.g. 600,000) | Saved |
| 12 | Split Rules | **Add New Rule**: e.g. 10% to your wallet, ₦5,000 to your beneficiary | The allocation bar fills up |
| 13 | Monnify bank simulator (websim.sdk.monnify.com) | Send money to **your salary account number** | n/a |
| 14 | Dashboard → **View Account Details** → **Check for new payments** | n/a | "1 new payment found"; the split runs |
| 15 | Bell icon / Transactions | Open the split | Transfers move from Pending to Success by themselves |
| 16 | Transactions | Click a row → **Download receipt**; try **Export CSV** and **Statement** | PDF/CSV downloads |

### Admin area
1. Log out (your name → Log out).
2. Go to http://localhost:5173/admin/login.
3. Sign in with the admin email and password from `appsettings.Local.json`.
4. Check **Overview**, **Manage Users** (open your test user), **Transfers**, **System Health** (ledger audit should say *Healthy*) and **Audit Log**.

---

## 7. Every day after that

1. Terminal 1: `cd …/paysplit-backend/src/PaySplit.Api && dotnet run --launch-profile http`
2. Terminal 2: `cd …/paysplit-web && npm run dev`
3. Open http://localhost:5173

Stop either one with **Ctrl+C**. Your data stays in `paysplit-backend/src/PaySplit.Api/data/`.

---

## 8. Addresses and ports

| What | Address |
|---|---|
| Web app | http://localhost:5173 |
| Admin sign-in | http://localhost:5173/admin/login |
| API | http://localhost:5080 |
| API health | http://localhost:5080/health |
| API docs | http://localhost:5080/scalar |
| Webhook (for Monnify) | http://localhost:5080/api/webhooks/monnify (needs a tunnel, see below) |

---

## 9. Optional extras

**Automatic splits without "Check for new payments" (webhooks)**
Monnify can't reach `localhost`, so open a free tunnel to the **API** (not the web app):
```bash
cloudflared tunnel --url http://localhost:5080
```
In Monnify → Developer → Webhook URLs, set `https://<your-tunnel>.trycloudflare.com/api/webhooks/monnify` for transactions and disbursements.

**Proper database migrations** (recommended before deploying)
```bash
dotnet tool install --global dotnet-ef
cd paysplit-backend/src/PaySplit.Api
dotnet ef migrations add InitialCreate
```
After that, when the database layout changes, run `dotnet ef migrations add <Name>`. The app updates the database on startup without losing data.

**Real email** (when you're ready)
Add this to `appsettings.Local.json` and restart (Brevo shown; Gmail works with `smtp.gmail.com` + an app password):
```json
"Email": {
  "Mode": "Smtp",
  "FromEmail": "your-verified-sender@example.com",
  "SmtpHost": "smtp-relay.brevo.com",
  "SmtpPort": 587,
  "SmtpUser": "your-brevo-smtp-login",
  "SmtpPassword": "your-brevo-smtp-key"
}
```

**Postman**
Import `postman/PaySplit.postman_collection.json` and run the folders in order. Tokens and IDs are saved for you.

**Checks**
```bash
cd paysplit-web && npm run typecheck          # front-end type check
cd paysplit-web && npm run build              # production build into dist/
cd paysplit-backend/tests/PaySplit.Tests && dotnet test   # backend unit tests
```

---

## 10. Troubleshooting

| What you see | Why | Fix |
|---|---|---|
| Pages say "We couldn't reach PaySplit", or Vite shows `proxy error … ECONNREFUSED` | The API isn't running | Start terminal 1 and wait for "Now listening on: http://localhost:5080" |
| API stops at startup with `OptionsValidationException … Monnify:ApiKey` (or similar) | A required setting is empty | Fill it in `appsettings.Local.json` |
| API error `SqliteException … no such column` | Old database from an earlier version | Delete `data/paysplit.db*` (section 3.3) |
| `error NETSDK1045 … net10.0` | Your .NET SDK is older than 10 | Install the .NET 10 SDK |
| `npm install` fails or Vite won't start | Node is too old | Install Node 20+ (`node -v`) |
| `address already in use` (5080 or 5173) | Something else is on that port | Close the other program, or restart your computer |
| No email code | Email is in Log mode | Look in **terminal 1** for "PaySplit code". Use **Click to resend** if it expired (codes last a few minutes) |
| KYC fails with "rejected our credentials" | Wrong Dojah App ID or secret | Fix them in `appsettings.Local.json` and restart the API |
| KYC: "couldn't confirm a live selfie" | Photo too dark or not front-facing | Use good light, face the camera, try again (5 tries a day) |
| Camera won't open | Browser permission | Allow the camera for localhost, or use **Upload photo** |
| Transfers stuck on "Awaiting OTP" | Monnify transfer MFA is on | Ask Monnify support to turn it off on your sandbox account |
| "Check for new payments" finds nothing | Money went to a different account, or hasn't settled yet | Check you used your PaySplit account number in the simulator; wait a minute, try again |
| Keeps sending you to the login page | Session expired, or mixing `localhost` and `127.0.0.1` | Sign in again, and always use `localhost` |
| Admin login says "not_admin" | Not the admin account | Use the Admin email/password from `appsettings.Local.json` |

### When you need help
Send:
1. What you clicked.
2. The **first red `fail:` line and the lines under it** from terminal 1, or the file `api.log`.
3. Any red lines from the browser console (press **F12** → Console), or the failing request's **Response** (F12 → Network).
