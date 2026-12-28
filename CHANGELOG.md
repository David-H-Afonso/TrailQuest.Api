# Changelog

## 1.2.0

A person can link their account to Household from its Integrations page. Household only reads the display name, today's steps and goal, and the current adventure; health data, workouts, tracks and the Garmin key stay out of reach. The link has no time-based expiry and can be closed from either application. It stays off until `Household__RedirectUris` lists the exact callback address. The `AddHouseholdLinks` migration is additive.

## 1.1.2

Updates the pinned ASP.NET runtime base to .NET 10.0.16, which the image scanner requires. The application does not change.

## 1.1.0

Accounts can sign in with an optional email as well as the username. Sessions last one year, survive closing the browser and can be listed and closed one by one (`/api/v1/auth/sessions`). Changing a password closes the other sessions; the owner can set a new password for any account, which closes all of its sessions. Passwords only have to be non-empty (up to 128 characters). The `AddEmailAndSessionDetails` migration is additive and keeps the sessions already open.

## 1.0.0 — unreleased candidate

First container-oriented release of the private activity archive and walking adventures. Independent API Git/image, .NET 10 LTS, safe offline owner bootstrap/recovery, persistent data/protection state, health probes, bounded archive reads/exports and complete dependency notices.

Single-active passports support leaving, confirmed switching and resuming without deleting saved progress. The upgrade keeps each profile's oldest passport active and saves the others as inactive.

Pushes to `main`/`master` automatically verify, build, scan and publish API images to GHCR. Default-branch images receive `latest`, branch and full-commit tags; matching version tags create non-overwritten numbered releases. Pull requests verify without publication.

Image scanning now uses the runner's UID/GID and a writable private cache home, preventing root-owned cache files from failing cleanup. Offline wrapper regressions cover successful scans, security blocks, malformed reports and scanner/export failures.

Optional trusted-LAN HTTP hosting now uses an explicit private-IP origin and a separate HttpOnly/Strict session cookie. Narrow dedicated private proxy CIDRs support dynamic Docker addresses without disabling origin/CSRF checks. HTTPS remains the default; public HTTP clients and broad/public trusted networks are rejected.

Optional `Hosting:LanHttpOrigin` lets the HTTPS domain and private-IP HTTP coexist. Cookies are selected per transport without changing authentication/key purposes; both sessions persist across recreation. Cross-origin requests between the registered accesses remain rejected.

Updated the pinned ASP.NET runtime base to the .NET 10.0.15 November security release for CVE-2026-114146, CVE-2026-114147 and CVE-2026-114149; the SDK and Ubuntu package pins remain unchanged.

Added an authenticated, date- and dataset-filtered Garmin JSON export, grouped by day and bounded by existing archive limits. It excludes credentials, original activity files and GPS tracks.

Migrations preserve activity, history, original start dates and stamps. See [release notes](RELEASE_NOTES.md) and [CasaOS upgrade/recovery](docs/CASAOS.md) for compatibility and operator checks.
