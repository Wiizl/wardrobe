# Wardrobe API

A small ASP.NET Core (.NET 10) REST API that backs up and restores the app's `wardrobe.json` and clothing photos.
It works like the TodoLists API. There is no database. Each account's files are stored in a Google Cloud Storage bucket:

```
users.json                          accounts (username, salted PBKDF2 password hash, security stamp)
users/{username}/data.json          that user's wardrobes and clothing items
users/{username}/images/*.jpg|png   that user's clothing photos (512 × 512 at most)
```

Swagger UI is at `/swagger`. To try the API there, call `POST /auth/login`, press **Authorize** and paste the token.

## Endpoints

| Method | Path | What it does |
|---|---|---|
| POST | `/auth/register` | Create an account (needs the invite code) |
| POST | `/auth/login` | Get a token (valid 180 days) |
| POST | `/auth/refresh` | Swap a valid token for a new one |
| POST | `/auth/change-password` | Change password. Other phones get logged out. |
| GET | `/auth/me` | Who the token belongs to |
| GET / PUT | `/data` | Download / upload the wardrobe data. `ETag` / `If-Match` stop an old phone from overwriting newer data (412). |
| GET | `/images` | List photo names |
| GET / PUT / DELETE | `/images/{name}` | One photo (raw JPEG or PNG) |

Login and register are limited to 10 attempts per minute per client.

## Run locally

```powershell
dotnet run --project server/Wardrobe.Api --launch-profile http
```

Then open http://localhost:5151/swagger. In Development the API stores files in `server/Wardrobe.Api/App_Data/`
(git ignores this folder), and the invite code is `dev-invite` (see `appsettings.Development.json`).
Port 5151 is used so it can run next to the TodoLists API (5141).

Debug builds of the app talk to this local API (emulator: `10.0.2.2`; phone on USB: run `adb reverse tcp:5151 tcp:5151`
first) and log in as a `debug` account
automatically (see `app/Services/CloudSync.Debug.cs`).

## Deploy to Cloud Run

Same steps as the TodoLists API, with its own bucket, secrets and service. If you use the same Firebase / Google Cloud
project, the gcloud CLI is already set up; skip `gcloud auth login` and the `services enable` line.

```powershell
$PROJECT = "your-firebase-project-id"
$REGION  = "europe-west1"
$BUCKET  = "$PROJECT-wardrobe-data"

gcloud config set project $PROJECT

# private bucket for the JSON file and photos
gcloud storage buckets create "gs://$BUCKET" --location=$REGION --uniform-bucket-level-access --public-access-prevention

# secrets: a random signing key, and the invite code you will type in the app when creating accounts
$bytes = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
$jwt = [Convert]::ToBase64String($bytes)
$jwt | gcloud secrets create wardrobe-jwt --data-file=-
"choose-an-invite-code" | gcloud secrets create wardrobe-invite --data-file=-

# a service account that may only touch this bucket and these secrets
gcloud iam service-accounts create wardrobe-api
$SA = "wardrobe-api@$PROJECT.iam.gserviceaccount.com"
gcloud storage buckets add-iam-policy-binding "gs://$BUCKET" --member="serviceAccount:$SA" --role=roles/storage.objectAdmin
gcloud secrets add-iam-policy-binding wardrobe-jwt    --member="serviceAccount:$SA" --role=roles/secretmanager.secretAccessor
gcloud secrets add-iam-policy-binding wardrobe-invite --member="serviceAccount:$SA" --role=roles/secretmanager.secretAccessor
```

Deploy (run this again after every server change):

```powershell
gcloud run deploy wardrobe-api --source server/Wardrobe.Api --region $REGION `
  --allow-unauthenticated --service-account $SA --max-instances 1 --memory 512Mi `
  --set-env-vars "Storage__Bucket=$BUCKET" `
  --set-secrets "Auth__JwtSecret=wardrobe-jwt:latest,Auth__InviteCode=wardrobe-invite:latest"
```

`--allow-unauthenticated` only means the app can reach the API. Every data endpoint still needs a login token.

The command prints the service URL (`https://wardrobe-api-....run.app`). Check that it matches `ApiUrl` in
`app/Services/CloudSync.cs` (it is preset for the `wardrobe-api` service in the same project and region as the
TodoLists API), and change it there if it does not.

After everyone has created an account, you can close registration: add a new version of `wardrobe-invite` with a long
random value nobody knows, then deploy again.
