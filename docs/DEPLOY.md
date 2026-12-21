# Deploying the live demo

One small Linux server runs everything with Docker Compose: the app, Postgres, the tooth-segmentation model and
Caddy for HTTPS. A Hetzner CX22 (2 CPUs, 4 GB, 40 GB disk, about $5 a month) is enough: at rest the stack uses about
1 GB of memory, and about 2 GB while the model labels a scan.

| File | What it does |
| --- | --- |
| `deploy/compose.prod.yaml` | Adds Caddy on ports 80 and 443, hides the app behind it, restarts everything after a reboot |
| `deploy/Caddyfile` | HTTPS for `PMS_DOMAIN`, with a certificate from Let's Encrypt |
| `deploy/.env.example` | The settings to fill in on the server, copied to `deploy/.env` (never committed) |
| `deploy/reset-demo.sh` | Drops the database and seeds fresh demo data, dated from today |

## 1. Rent the server

In the Hetzner Cloud console, create a project and add a server:

- **Location:** any (Ashburn or Hillsboro are closest to the US West Coast).
- **Image:** Ubuntu 24.04.
- **Type:** CX22 (shared, x86).
- **SSH key:** paste your public key (`cat ~/.ssh/id_ed25519.pub`; make one with `ssh-keygen -t ed25519` if needed).

Note the server's IPv4 address. The steps below call it `SERVER_IP`.

## 2. Install Docker

```bash
ssh root@SERVER_IP
curl -fsSL https://get.docker.com | sh
ufw allow OpenSSH && ufw allow 80 && ufw allow 443 && ufw --force enable
```

## 3. Copy the code and the scans

From your Mac, in the repository folder. The scan library is about 5 GB and is never in git, so it goes separately;
`rsync` can be stopped and run again and it picks up where it left off.

```bash
git bundle create /tmp/pms.bundle main
scp /tmp/pms.bundle root@SERVER_IP:/tmp/
rsync -a --partial scan-library/ root@SERVER_IP:/opt/scan-library/
```

On the server:

```bash
chmod -R a+rX /opt/scan-library   # the app runs as its own user and must be able to read the scans
git clone -b main /tmp/pms.bundle /opt/dental-pms
cd /opt/dental-pms
cp deploy/.env.example deploy/.env
nano deploy/.env
```

In `deploy/.env`:

- `PMS_DOMAIN`: your domain, or with none, the server's IP with dashes and `.sslip.io`, for example
  `203-0-113-7.sslip.io`. If you use your own domain, first point an `A` record at `SERVER_IP`.
- `PMS_DB_PASSWORD`: the output of `openssl rand -hex 24`.
- `PMS_DEMO_PASSWORD`: the password reviewers sign in with.
- `PMS_ANTHROPIC_API_KEY`: optional; without it the agents and presentations use rules and templates.

## 4. Start it

```bash
cd /opt/dental-pms
docker compose -f compose.yaml -f deploy/compose.prod.yaml --env-file deploy/.env up -d --build
```

The first build takes about 10 to 15 minutes on a CX22 (the .NET app, the React client and CPU PyTorch). Seeding
then labels the demo scans. Follow it with:

```bash
docker compose -f compose.yaml -f deploy/compose.prod.yaml --env-file deploy/.env logs -f migrate caddy
```

When `migrate` exits and Caddy reports its certificate, open `https://PMS_DOMAIN` and sign in as `admin`.

## 5. Reset the demo every night

Reviewers share the demo accounts, so put the data back every night at 3 AM Pacific (11:00 UTC):

```bash
(crontab -l 2>/dev/null; echo '0 11 * * * chmod -R a+rX /opt/scan-library && /opt/dental-pms/deploy/reset-demo.sh >> /var/log/pms-reset.log 2>&1') | crontab -
```

Run `/opt/dental-pms/deploy/reset-demo.sh` by hand at any time for a clean demo.

## Updating

From your Mac, after committing on `main`:

```bash
git bundle create /tmp/pms.bundle main
scp /tmp/pms.bundle root@SERVER_IP:/tmp/
```

On the server:

```bash
cd /opt/dental-pms && git pull /tmp/pms.bundle main
docker compose -f compose.yaml -f deploy/compose.prod.yaml --env-file deploy/.env up -d --build
```

## Notes

- **Texts, emails, payments and claims** are all simulated; nothing leaves the server.
- **Claude costs** are capped by `PMS_AGENT_MAX_RUNS` calls a day across all visitors.
- **Licences:** the Teeth3DS scans and the iMeshSegNet checkpoint are for non-commercial use, the DenPAR X-rays are
  CC BY 4.0, and the tooth chart images are AGPL; credits are in the README and `src/client/public/teeth/NOTICE.md`.
