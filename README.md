<p align="center"><img src="docs/images/logo.png" width="110" alt="Airhand logo: a mouse pointer with sound waves"></p>

<h1 align="center">Airhand</h1>

<p align="center"><b>Say it or type it, and your Windows laptop does it.</b><br>
Airhand works in your own apps, makes your Excel, Word and PowerPoint files, and can run without sending anything to the cloud.</p>

<p align="center">
<a href="https://github.com/imridulagarwal/airhand/releases/latest"><b>Download for Windows</b></a> ·
<a href="docs/SETUP.md">Setup guide</a> ·
<a href="#what-it-can-do">What it can do</a> ·
<a href="#the-activity-page">Activity page</a> ·
<a href="#good-to-know">Limits</a>
</p>

<p align="center"><img src="docs/images/listening.png" width="560" alt="The Airhand bar while it listens, with the recognised words"></p>

Hold a key and talk. Your words appear on the bar. Let go, and it starts. You can go on working while it does.

> Independent project, not made or endorsed by OpenAI, Anthropic or Microsoft. The windows in these pictures show made-up requests and names.

## Install

One file: **[Airhand-Setup-1.0.0.exe](https://github.com/imridulagarwal/airhand/releases/latest)** (368 MB, Windows 10 or 11, 64-bit, no admin rights).

At the first start you choose who does the thinking: an open-source AI on your computer, or ChatGPT. The download of the AI starts only after that.

<img src="docs/images/welcome.png" width="520" alt="First window: this computer, ChatGPT, or not now">

The setup isn't signed yet, so Windows may warn you or block it. The [setup guide](docs/SETUP.md) goes through every step, including that one.

## What it can do

| Say something like | What happens |
|---|---|
| "Build a financial model with revenue 250 crore growing 12 percent and EBITDA margin 18 percent for 5 years" | An Excel file with assumptions, profit and loss, cash flow and a balance sheet that balances, all with live formulas |
| "Create an EMI schedule for a loan of 25 lakh at 8.5 percent for 5 years" | Every month with interest, principal and balance |
| "Make a budget for the team offsite", "make a tracker for our vendors" | A formatted sheet, ready to fill in |
| "Add a total row", "add a growth column" | Changes the open Excel sheet. "Undo" takes it back |
| "Write a one-page memo about the new travel policy", "make 5 slides about our new branch" | A Word or PowerPoint file |
| "Write an email to Priya that the meeting moves to Monday" | A draft in Outlook. You press Send |
| "Find Nadia's mails about the site visit" | Searches the classic Outlook you have open |
| "Search YouTube for guitar lessons", "click the export button" | Works in the window in front of you, browser included |
| "Where is the print button?" | Draws a circle around it |
| "What does EBITDA mean?" | A short answer |
| "Scroll down", "new tab", "open Excel", "mute" | Happens at once, without any AI |
| "Remember that budgets are always in lakh" | Used in later tasks |

<img src="docs/images/excel-model.png" alt="Profit and loss, balance sheet, cash flow and chart that Airhand built in Excel">

*Built by Airhand from the first sentence in the table. [Open the file](samples/Financial%20model.xlsx).*

**Several tasks in line.** Give the next one while the first still runs. You can reorder, pause or cancel them with a click or by voice ("make the fourth task priority").

<img src="docs/images/tasks.png" width="330" alt="Task list with a finished, a running and three waiting tasks">

**You stay in charge.** If you use the mouse or keyboard while a task needs them, it waits until you stop. **Esc twice** stops it. It asks before it sends, buys, deletes or submits something, and it never types passwords.

<img src="docs/images/asks-first.png" width="560" alt="Airhand asks before it clicks Send">

## How it's different

| | Airhand | OpenAI Skydive |
|---|---|---|
| Where the AI runs | On your laptop. ChatGPT only if you pick it | OpenAI's servers |
| Cost | Free with a local model | ChatGPT Pro or Business Premium. 50 credits a minute at normal speed, and listening counts |
| What it sees | Reads the names of buttons and fields. Takes a picture only when it needs one | A live video of your whole screen |
| Code | Open, MIT licence | Not published |
| Quick reactions on screens it has never seen | Slower | **Better.** It is built for live work |
| Mac | No | **Yes** |

About Skydive: [OpenAI](https://openai.com/index/meet-skydive/) and its [Help Center](https://help.openai.com/en/articles/20001745-using-skydive-on-mac-and-windows), read on 30 December 2026.

Where Airhand is the better choice:

- **Privacy.** With a local model, nothing about your work leaves the laptop.
- **Dependable spreadsheets.** Financial models, loans and budgets are written by fixed rules and checked for errors. The AI only fills in words and choices, so a weak model can't break a formula.
- **No running cost**, and nothing is used while you're quiet.
- **You can see what happened.** The activity page shows every step and its time.

Pick Skydive for the fastest live control and for hard tasks on unfamiliar screens.

## Why it's quick on a laptop

- **Small commands skip the AI.** "Scroll down" or "open Excel" run directly.
- **It reads names, not pixels**, and only those that fit your request. Sending 24 names instead of 60 cut a screen step from 9.6 to 4.4 seconds.
- **It builds files through Office itself**, not by clicking and typing into cells.
- **It gets ready while you talk.** The AI starts loading as soon as you hold the key.
- **It uses the laptop's own graphics chip**, so no gaming card is needed.
- **It rests when you do.** Idle, it used 0.02% of the processor. The model leaves the memory after 20 quiet minutes.

Measured on one laptop (Intel Core 7 250U, built-in graphics, 32 GB), with Qwen3.5 4B already loaded:

| Task | Time |
|---|---|
| Find mails in the open Outlook | 0.8 s |
| Loan schedule | 4 to 9 s |
| Financial model, 3 linked statements | 6 to 11 s |
| Press a button in a window | 7 to 17 s |
| Budget | 20 to 25 s |
| Memo, or 5 slides | 30 to 40 s |

After a quiet period, loading the model adds 10 to 40 seconds. Clear requests for a financial model or a loan schedule don't wait for it.

## Pick who does the thinking

Your voice is turned into text on your computer in every case.

### Without ChatGPT

A model runs on your laptop. No account, no fee, no internet once it is downloaded. The suggested one is **Qwen3.5 4B** (3.4 GB to download, about 7 GB of memory while it's loaded). The models page lists others, how fast each would be on *your* computer, and what it's good for.

<img src="docs/images/models.png" width="560" alt="Models page with speed estimates for each model">

### With ChatGPT

Sign in once with your own ChatGPT account, on OpenAI's page in your browser. Airhand never sees your password. Then use it for single tasks, or switch on "Let ChatGPT do every task". It's better at long, unusual or many-step work.

For those tasks, your request, pictures of your screen, the Excel cells you can see and memory notes that fit go to OpenAI, and count towards your plan. Airhand asks before the first time. This uses OpenAI's own [Codex app-server](https://github.com/openai/codex).

### With the Claude add-in

If you have Claude's add-in in Excel, Word or PowerPoint, Airhand can hand it your request. For Office files it asks who should do it.

### With no AI at all

Small commands, financial models and loan schedules still work.

## Works in your own browser

Airhand has no browser of its own and needs no extension. It uses the window you already have open, with your own tabs and sign-ins, as you would: it reads the names on the page, clicks, types and scrolls.

- "Search YouTube for guitar lessons"
- "Click the export button"
- "Go back", "new tab", "next tab", "refresh"

It knows Chrome, Edge, Firefox, Brave and Opera. A full task was tested in Edge, the others not yet. It asks before it presses something like Buy, Post or Delete, and it doesn't fill in passwords.

## The activity page

Click the chart sign on the bar. Everything here stays on your computer, and you can switch it off or delete it.

### What was done

Every request, whether it worked, who did it and how long it took. Click one to see each step. The coloured line shows where the time went: **model** (reading, thinking, writing), **tools** (looking, clicking, building files), **speech** and **waiting** (for you, or in line).

<img src="docs/images/activity-done.png" width="640" alt="List of requests with coloured time lines, one opened to show its steps">

### Performance

Is it the AI that's slow, or the app it works in? This page tells you.

- **Worked**: the share that succeeded, without the ones you stopped yourself
- **Usual time**: half of your requests were faster than this
- **Model's share**: if it's high, a smaller model would help. If it's low, the time goes into apps
- **Requests each day**, and a table for each model and each tool: how often, how fast, how many tokens

<img src="docs/images/activity-performance.png" width="640" alt="Performance page with success rate, time split, requests each day and a table of models">

### Memory

What you told it, names it listens for, and what it noticed. "When I say Outlook I mean my open inbox" is enough to teach it. Delete any entry with a click. Only your own requests get in, never text from a web page or an email.

<img src="docs/images/memory.png" width="640" alt="Memory page with notes, names and last requests">

## Make it yours

Three themes, your own keys, and a bar that hides itself until you need it.

<img src="docs/images/themes.png" alt="The themes Midnight, Paper and Marigold">

## Privacy

| What | Where it goes |
|---|---|
| Your voice | Stays on your computer, not saved |
| Requests, history, memory, settings | Stay on your computer. ChatGPT or an add-in gets a request, and notes that fit, only if it does that task |
| Pictures of the screen | Not saved. Sent to OpenAI only for tasks that you give to ChatGPT |
| Looking for models, and downloading them | Asks huggingface.co for the list and the files |
| Usage statistics | None. Airhand has no server |

## Good to know

- **Not signed.** Windows may warn or block. On a work computer, ask your IT team first.
- A small model makes mistakes. **Read texts and check numbers before you use them.** Figures you didn't give appear as `[figure]`.
- It can't control windows that run as administrator, permission prompts or the lock screen.
- The local model can't change an open Word or PowerPoint file. It offers ChatGPT or the add-in for that.
- Files need Microsoft Excel, Word or PowerPoint on the computer. Mail needs the classic Outlook.
- Voice works in English and Hindi. The app itself is in English.
- Made and tested on one laptop so far. Not tested: several screens, computers with 8 GB of memory, a hand-over to the Claude add-in from start to end.

Something doesn't work? [Open an issue](https://github.com/imridulagarwal/airhand/issues). Leave out private details from your screen.

## For developers

C# and WPF on .NET 10, without Electron. [BUILDING.md](BUILDING.md) says how to build it, [ARCHITECTURE.md](ARCHITECTURE.md) how it works and why.

## Licence

[MIT](LICENSE). Bundled programs keep their own licences: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Parts of the ChatGPT connection follow [Opensky](https://github.com/saadkamal/opensky) by Saad Kamal.
