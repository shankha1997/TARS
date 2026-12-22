<div align="center">

<img src="docs/readme/hero.svg" width="100%" alt="TARS. Your docs, out loud. A clay robot with Gemini, Supabase and ElevenLabs orbiting it.">

<h3>An open-source voice agent that answers from your own documents.</h3>

<a href="LICENSE"><img alt="license MIT" src="https://img.shields.io/badge/license-MIT-2FB065?style=flat-square"></a>
<img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&logo=dotnet&logoColor=white">
<img alt="Angular 22" src="https://img.shields.io/badge/Angular-22-DD0031?style=flat-square&logo=angular&logoColor=white">
<img alt="Supabase pgvector" src="https://img.shields.io/badge/Supabase-pgvector-0F6A35?style=flat-square&logo=supabase&logoColor=white">
<img alt="Google Gemini" src="https://img.shields.io/badge/Google-Gemini-3B6FF0?style=flat-square&logo=googlegemini&logoColor=white">
<img alt="ElevenLabs voice" src="https://img.shields.io/badge/ElevenLabs-voice-1B2030?style=flat-square&logo=elevenlabs&logoColor=white">

[See it answer](#see-it-answer) · [How it works](#how-it-works) · [Quickstart](#quickstart) · [Use the endpoint](#use-the-endpoint) · [Security](#security)

</div>

You have guides, SOPs and manuals that nobody reads. TARS turns them into an assistant you can put inside your own app. People ask a question, and it writes the answer, shows the matching screenshots and reads the steps aloud.

You run it yourself, with your own Gemini, Supabase and ElevenLabs keys.

## See it answer

<img src="docs/readme/demo.svg" width="100%" alt="Illustration: a question is asked, the answer appears word by word with three steps, a screenshot follows, and a voice reads each step while the matching part of the screenshot is highlighted.">

<sub>Illustration with sample content. How your app displays the answer is up to you.</sub>

| Feature | What it means |
|---|---|
| 📚 **Answers only from your documents** | If they don't cover the question, TARS says so instead of guessing. Every answer lists its sources. |
| 🖼️ **Shows the screen** | Screenshots and diagrams inside your files come back next to the steps they belong to. |
| 🔊 **Explains out loud** | The voice comes with the start and end time of each step, so your app can follow along. |
| ⚡ **Streams as it writes** | Text appears while Gemini is still writing. The voice follows once the text is complete. |
| 🧩 **One endpoint per project** | Each project has its own documents, API key and address. |
| 🔎 **Reads scanned pages** | PDF, Word, Markdown and text files, with text recognition for scanned PDF pages. |

## How it works

<img src="docs/readme/pipeline.svg" width="100%" alt="Documents go into Supabase, Gemini answers from them, ElevenLabs reads the answer aloud, and your app gets it all from one endpoint.">

1. **Upload.** TARS splits your documents into sections, pulls out the pictures and stores everything in your Supabase project.
2. **Ask.** It finds the sections closest to the question. If none is close enough, it declines to answer.
3. **Answer.** Gemini writes the answer from those sections only.
4. **Speak.** ElevenLabs turns the answer into audio, if you asked for voice.

## Quickstart

**You need** [.NET SDK 10](https://dotnet.microsoft.com/download), [Node.js 20.19+](https://nodejs.org), and accounts at [Supabase](https://supabase.com), [Google AI Studio](https://aistudio.google.com/apikey) and [ElevenLabs](https://elevenlabs.io).

**1. Get the code and start the API**

```shell
git clone https://github.com/shankha1997/TARS.git
cd TARS
dotnet run --project backend/Tars.Api
```

**2. Start the studio in a second terminal**

```shell
cd TARS/frontend/tars-ui
npm install
npm start
```

**3. Open http://localhost:4200 and paste your keys**

<img src="docs/readme/setup.svg" width="100%" alt="Three keys, Supabase, Gemini and ElevenLabs, are checked one after the other. Then the endpoint is ready.">

| Service | What to paste |
|---|---|
| **Supabase** | Project URL, secret key (`sb_secret_…` or `service_role`) and the Session pooler connection string. TARS needs the connection string to create its tables. |
| **Gemini** | API key |
| **ElevenLabs** | API key with **Text to Speech** access |

**4. Create your agent.** Add a project under **Projects & API**, upload files in **Knowledge Base**, try it in **Chat Playground**, then copy the ready-made code from **API & Key**.

## Use the endpoint

```bash
curl -N -X POST "http://localhost:5055/api/v1/projects/your-project/chat/stream" \
  -H "Content-Type: application/json" \
  -H "X-Project-Api-Key: <YOUR_PROJECT_API_KEY>" \
  -d '{"question":"How do I approve a leave request?","voice":true}'
```

The reply is a stream of server-sent events:

<img src="docs/readme/stream.svg" width="100%" alt="Event order: status, delta, step, images, sources, done, audio.">

| Event | What it carries |
|---|---|
| `status` | What TARS is doing now |
| `delta` | The next piece of text |
| `step` | One finished step |
| `images` | Matching screenshots, as signed links |
| `sources` | The document sections used |
| `done` | The complete answer |
| `audio` | The spoken answer: MP3 as base64, with step times. Only with `"voice": true` |

Also handle `reset` (discard the text so far), `error` and `audio_error`. The full contract is in [docs/sdd/API.md](docs/sdd/API.md).

<details>
<summary><b>JavaScript: show the text and play the voice</b></summary>

```js
async function ask(question, onText) {
  const res = await fetch("http://localhost:5055/api/v1/projects/your-project/chat/stream", {
    method: "POST",
    headers: {
      "Content-Type": "application/json",
      "X-Project-Api-Key": "<YOUR_PROJECT_API_KEY>"
    },
    body: JSON.stringify({ question, voice: true })
  });
  if (!res.ok) throw new Error((await res.json()).error);

  const reader = res.body.pipeThrough(new TextDecoderStream()).getReader();
  let buffer = "", answer = null;
  while (true) {
    const { value, done } = await reader.read();
    if (done) return answer;
    buffer += value;
    const blocks = buffer.split("\n\n");
    buffer = blocks.pop();
    for (const block of blocks) {
      const type = block.match(/^event: ?(.*)$/m)?.[1];
      const json = block.match(/^data: ?(.*)$/m)?.[1];
      if (!json) continue;
      const data = JSON.parse(json);
      if (type === "delta") onText(data.text);
      if (type === "done") answer = data; // answer, steps, images, sources
      if (type === "audio")
        new Audio(`data:${data.contentType};base64,${data.audioBase64}`).play();
      if (type === "error") throw new Error(data.error);
    }
  }
}

// Call it from a click, so the browser allows sound.
ask("Walk me through the steps", text => console.log(text));
```

</details>

**Calling it from a website?** Allow the site's address with `App__AllowedCorsOrigins__0=https://your-app.example`. Visitors can see any key used in browser code, so call TARS from your server if that matters.

## Security

- **Your Gemini, Supabase and ElevenLabs keys stay on your machine.** They are encrypted there and never sent back to the browser.
- **Only the endpoint is public.** The studio has no login, so its API answers only to the computer running it. Signed file links also work from elsewhere. Set `App__AllowRemoteStudio=true` only behind your own login.
- **Keep `backend/Tars.Api/keys/` when you move TARS.** Without that folder, saved keys can't be read. Never commit it.

## More

<details>
<summary><b>The studio, page by page</b></summary>

| Page | What you do there |
|---|---|
| **Setup** | Paste, check and replace your three keys |
| **Command Center** | See connection health, remaining Gemini quota and totals |
| **Analytics** | Follow usage, answer quality and failures |
| **Projects & API** | Create projects, manage keys, copy code |
| **Knowledge Base** | Upload up to 50 files at once (30 MB each) and inspect what was read |
| **Chat Playground** | Try questions with voice and screenshots |
| **Chat History** | Replay past conversations, including those from your app |
| **AI Settings & Usage** | Choose models, set limits, test connections |

</details>

<details>
<summary><b>Configure with a file instead of the Setup page</b></summary>

Run `database/supabase/001_schema.sql` in the Supabase SQL Editor (safe to run again) and copy the environment template:

```powershell
Copy-Item .env.example .env
```

Supported `.env` variables (loaded early by `DotEnvLoader` in `backend/Tars.Api/Program.cs`):
- `CONNECTION_STRING` → `ConnectionStrings:DefaultConnection` (Supabase Session Pooler URI/connection string on port `5432`)
- `SUPABASE_URL` → `Supabase:Url`
- `SUPABASE_SERVICE_ROLE_KEY` → `Supabase:ServiceRoleKey` (`sb_secret_...` or legacy `service_role` key; server-side only)
- `SUPABASE_PUBLISHABLE_KEY` → `Supabase:PublishableKey`
- `SUPABASE_FILES_BUCKET` / `SUPABASE_IMAGES_BUCKET` → `tars-files` / `tars-images`
- `GEMINI_API_KEY` → `Gemini:ApiKey`
- `APP_HMAC_SECRET` → `App:HmacSecret`
- `ELEVENLABS_API_KEY` → voice (optional `ELEVENLABS_VOICE_ID`, `ELEVENLABS_MODEL_ID`)

A key saved in Setup wins over the one in `.env`.

</details>

<details>
<summary><b>Repository layout</b></summary>

```text
backend/
  Tars.Domain/           Zero-dependency entities, catalogs, enums, domain exceptions, math/text helpers
  Tars.Application/      DTOs, repository/service interfaces, RAG & document services, options, DI
  Tars.Infrastructure/   Npgsql + Dapper repos, .env loader, DPAPI security, Gemini/Supabase pgvector/Storage clients, BRD parsers
  Tars.Api/              ASP.NET Core Web API (.NET 10) composition root, thin controllers & exception middleware
  Tars.Api.Tests/        xUnit deterministic test suite (RAG gating, visual extraction, Clean Architecture, .env, Supabase)
frontend/tars-ui/        Angular 22 Clean Architecture SPA ("Clay Lab" dark and light themes) with 4-file components & Vitest specs
database/
  supabase/001_schema.sql  Idempotent PostgreSQL 17 + pgvector + RLS + Storage bucket DDL (10 tables, zero seed data)
```

</details>

<details>
<summary><b>Build and test</b></summary>

```shell
dotnet test backend/Tars.Api.Tests
cd frontend/tars-ui
npm run build
npm test
```

</details>

## License

[MIT](LICENSE). Use it, change it and ship it, commercially too.
