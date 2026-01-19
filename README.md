# PCHC Return ICL Viewer (.NET 8)

A small web app that:
- Accepts a PCHC Return ICL file (.ICL)
- Parses Return records (Type 31/32/33) and related images (50/52)
- Displays the **Return Check Report** and extracted check images (if available)
- Allows downloading the report as CSV

## Local run

```bash
dotnet restore
dotnet run
```

Then open the printed URL.

## Deploy to Render (Docker)

1. Push this repo to GitHub.
2. In Render: **New +** → **Web Service**
3. Select your repo
4. Runtime: **Docker**
5. Deploy.

Render provides a `PORT` env var sometimes; the app supports it. The Dockerfile also sets `ASPNETCORE_URLS`.

## Parsing / mapping (updated spec)

- DIN (15) = Type 31 positions 63–77 (ECE Institution Item Sequence Number)
- Serial (10) = Type 33 positions 21–30
- BRSTN (9) = Type 31 (03–10 + 11)
- Account (12) = Type 31 (12–23)
- TC (3) = Type 31 (24–26)
- Amount (12) = Type 31 Check Amount (39–50)
- BOFD-BRSTN (9) = Type 32 (50–58)
- Credit Account (14) = Type 32 (36–49)
- BIN (3) = first 3 digits of BOFD-BRSTN (derived)
- Reason Code (1) = Type 31 (51)

Images:
- Type 50 gives expected image size.
- Type 52 payload is scanned for TIFF/JPEG signature; the app extracts `ImageViewDataSize` bytes.
