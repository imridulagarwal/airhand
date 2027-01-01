# Airhand: research and architecture

Version 1.1.0, 1 January 2027. These are the notes from building it: what was found, what was decided and what was measured, all on one laptop. Until 0.2.1 the app had another name. How to use it: [README.md](README.md).

**Decisions**

| Question | Answer |
|---|---|
| Approach | Our own native Windows app |
| AI | Since 0.2.0 a local model runs everything. For Office tasks it offers the Claude add-in. ChatGPT through Codex only when chosen |
| Voice | Hold a key to talk, recognised on the laptop, plus a text bar |
| Approvals | Only risky actions: send, buy, delete, submit |
| Priority apps | Office, Outlook and Teams, Chrome or Edge, Files and Settings |

Pictures and reasoning are kept to a minimum by default, to save the plan.

Labels: **[OpenAI]** stated by OpenAI. **[Inspection]** one blogger's teardown of the Mac app, not confirmed by OpenAI. **[Source]** read in a clone's code or docs. **[Measured]** tested on this laptop. **[Target]** a goal, not a result.

## 1. Findings that shape the project

1. **Official Skydive already runs on Windows.** Since 18 December 2026 it is in the ChatGPT desktop app for Windows 10 (build 19041) and later, rolling out account by account. It needs Pro or Business Premium. Plus and Business Standard get one hour a week until 2 January 2027. [OpenAI]
2. **OpenAI has not published Skydive's code.** We can copy its behaviour, not its implementation.
3. **We cannot match its speed through a supported route.** Skydive streams live video into the model. No OpenAI page we read offers that to other apps. Its private endpoint is off the table: undocumented, and likely to break.
4. **The Codex sign-in route is supported.** OpenAI documents "Continue with ChatGPT" for third-party apps, running through Codex app-server. It covers text and images (Responses API). Live voice through it is experimental, and there is an open bug report of it failing for this kind of sign-in.
5. **An `.exe` built here does run here.** Smart App Control is enforcing, yet a locally compiled unsigned test program ran. [Measured, one test, .NET Framework build]

## 2. How OpenAI's Skydive works

| Area | What is known |
|---|---|
| Purpose | Doing tasks across desktop apps by voice or text; teaching software by drawing on screen; accessibility [OpenAI] |
| Model | GPT-6.1 Terra [OpenAI system card] |
| Screen input | Continuous live feed of the whole desktop, including while actions run [OpenAI]. H.264 over WebRTC [Inspection]. Frame rate and resolution: not published |
| Voice | Streamed straight into the model as audio tokens [OpenAI] |
| Speed | 17x (Default) or 26x (Fastest) quicker than older ChatGPT computer use at seeing new information and clicking. About 2 min per OSWorld 2.1 task, against 11 before [OpenAI] |
| Actions | 17 verbs: click, drag, move, scroll, type, press, hotkey, paste, wait, screenshot, launch, spotlight, space_left, space_right, canvas, confirm, hangup [Inspection] |
| Drawing | Pointers, circles, annotations and text; removable by asking or with an X [OpenAI] |
| Cursor | Its own cursor, or the system pointer [OpenAI / Inspection] |
| Taking over | Moving the mouse or typing can pause it; Esc twice stops it; Ctrl+Shift+Space opens it on Windows [OpenAI] |
| Safety | Two-tier checks before an action completes; pauses before sending or permanently deleting [OpenAI] |
| Usage cost | 50 credits/min at Default, 500/min at Fastest; listening counts. Pro 100 is about 5 h/week [OpenAI]. Tokens per minute: not published |

**On token efficiency:** Skydive buys speed with constant streaming, so it uses allowance even while you are silent. A request-driven app uses nothing while idle. It will be slower to react but cheaper to leave open.

## 3. What the clones do, and why they struggle on Windows

| Project | Built with | Windows state | Worth reusing |
|---|---|---|---|
| Skyfall | Swift, Gemma on Apple Neural Engine | None; tied to Apple hardware | The cascade: rules, then control names, then screen text, then vision |
| Freefall | Python brain, Rust clients | Preview. Start-menu version only shows what it would do; real mouse control is refused | Windows capture and input lessons |
| Opensky | Electron, small C# helper | Signed installer, works, many Windows bug reports | Codex integration, own-pointer technique, image de-duplication |

All three are MIT licensed (Skyfall is MIT / Apache 2.0), so code can be reused with attribution.

Windows problems reported by their users, and our answer:

| Problem | Our design |
|---|---|
| "Paused, you took control" when nobody did | Tag our own input and compare against real hardware input; ignore small mouse jitter |
| "The target changed" from a clock or video elsewhere | Check only the target control, never the whole screen |
| Wrong clicks with scaling or two monitors | Physical pixels everywhere, per-monitor DPI aware, tested at 150% |
| Garbled typing in Windows 11 Notepad | Paced typing, then read the field back |
| Clicks landing one button off | Prefer the named control; use image coordinates only when there is none |
| Antivirus quarantining helper processes | One process, no PowerShell children |

## 4. The test laptop

| Item | Value | Effect |
|---|---|---|
| CPU / GPU | Core 7 250U, Intel integrated graphics | Local vision model will be slow |
| RAM | 31.7 GB, 15.7 GB free when checked | Enough for a 2B to 4B vision model |
| Screen | 1920x1200 at 150% | Scaling must be right from day one |
| Rights | No admin rights, third-party antivirus | Per-user install only |
| Capture | 45 ms, plus about 33 ms to shrink and compress (122 KB) [Measured] | Already fine; the modern capture API should be faster |
| Reading controls | 1.6 s for one window, first read [Measured, one sample] | Must run in the background and be cached |

## 5. Proposed design

One native Windows app in C# on .NET, per-user installer, no admin. Reasons: direct access to capture, accessibility, input and overlay APIs; one process; no Electron or Python to ship.

```
 Hotkey / mic / text bar
          |
   Local commands ("scroll down", "open Excel") --> act now, no model, no tokens
          | no match
   Observer: picture + control list, taken when a request starts and after each batch
          |
   Model connection: ChatGPT via Codex | local model
          | batch of up to 8 steps
   Safety gate --> ask you before send / buy / delete / credentials
          |
   Actor: named control first, then borrowed pointer, then SendInput
          |
   Check result --> next step, or done
          |
   Overlay: own cursor, circles, arrows, labels, live status
```

| Part | Implementation |
|---|---|
| Screen | GDI capture, only when the model needs a picture. It was fast enough, so the planned Windows.Graphics.Capture was not needed. Our overlay is excluded from captures |
| Controls | UI Automation, read together with the picture. At most 60; with more, the ribbon gets half |
| Mouse | Press the control directly where the app allows it, so your pointer never moves. Otherwise borrow the pointer briefly and put it back |
| Typing | Paced key input; the next picture shows the result. Never types into password fields |
| Drawing | Transparent click-through window per monitor |
| Stop | Esc twice or the chosen stop key, or a click on the task. Real mouse or keyboard use only pauses it |
| Speech | whisper.cpp with the small model, only on this laptop; Windows voices for replies |
| ChatGPT | Codex app-server as a child process, with its shell, file, web and plugin tools turned off. We never read its sign-in file |
| Local model | llama.cpp with Qwen3.5 4B on the Intel graphics; bigger files run on the processor. Answers must fit a fixed form (JSON schema). Section 10 |
| Storage | A small settings file per user. No screenshots or sound saved |

**Builds.** Spreadsheets, documents and slides don't go through clicks and typing. ChatGPT writes compact lines (`A5:G5: EBITDA | 20 | =C4*Assumptions!C5`), and each line runs through Office's own interface the moment it arrives. The app does the formatting, looks for formula errors, checks that the balance sheet balances and that equity follows from profit and dividends, and sends only the mistakes back, as text. Formulas that reach outside the workbook are refused. Code: `Build.cs`, `ExcelBuilder.cs`, `PageBuilders.cs`.

**Live video is not possible here.** The connector accepts live sound but only single pictures (looked up in its program file). So the screen can't be streamed to the model, but the answer can be streamed to the screen.

**Cannot control:** windows running as administrator, UAC prompts, the lock screen. Windows blocks this and we will not work around it.

## 6. Speed and token plan

| Technique | Effect |
|---|---|
| Local commands | Zero tokens |
| Send a picture only at decision time | Zero tokens while idle |
| Skip the picture if the screen is unchanged | Saves about 1,100 tokens a step (Opensky's estimate for a 1440 px image) |
| Send only the active window when possible | Fewer pixels and better aim |
| Send at most about 60 relevant controls | Keeps the text smaller than another picture |
| Up to 8 steps per reply | Fewer round trips, the largest time saving |
| Stable instructions first, low reasoning effort | Better caching, shorter waits |
| Usage meter in the bar | Tokens and time per task, visible to you |

| Measure | [Target] |
|---|---|
| Local command to visible action | under 150 ms after recognition |
| ChatGPT step, end to end | 2 to 4 s |
| Local model step on this laptop | about 5 s |
| Idle CPU | under 2% |

## 7. Build order

1. **Foundation:** capture, controls, mouse, typing, overlay, stop key. Tested on Notepad, Calculator, Explorer, Edge, Excel and Outlook, without a model.
2. **ChatGPT connection:** sign-in, steps, approvals, usage meter. First useful version.
3. **Voice:** on-device recognition, spoken replies.
4. **Local model:** benchmark on this laptop, then ship or drop.
5. **Installer:** single setup `.exe`, start at login, uninstall. Test with Smart App Control and an antivirus on.
6. **Optional live mode:** continuous voice with an API key. Not started.

Each stage ends with a repeatable task test: success rate, time per step, tokens per task.

## 8. Risks

- **Work computers.** Screen contents go to OpenAI in ChatGPT mode, and antivirus software may react to an app that sends input and watches keys. If something is blocked, the answer is IT approval, not a workaround.
- **Unsigned installer.** It may be blocked on other PCs, or here after a rebuild. A signing certificate fixes this and costs money.
- **Codex changes.** The interface moves quickly; we pin a tested version.
- **Screen text can carry hostile instructions.** Only your words count as commands, and risky actions always ask.

## 9. Measured results, 30 December 2026

One run each unless noted, on battery or charging, with other apps open. Expect some variation.

| Task through ChatGPT (GPT-6.1 Terra, normal speed) | Time | Result |
|---|---|---|
| Excel: open, budget table with a total formula | 22 s | Right |
| Excel: "show me where conditional formatting is" | 4.3 s | Circled, nothing clicked |
| Excel: make the header bold | 6.6 s | Right |
| Word: open, bold heading and two bullets | 33 s (before the splash-screen fix) | Right |
| PowerPoint: open, title and subtitle | 22 s | Right |
| Edge: open Wikipedia and search | 21 s | Right |
| File Explorer: open a folder and count | 9.4 s | Right |
| Whole app, question about the window in front | 3.1 s | Right |

| Build, streamed (GPT-6.1 Terra, one run per row) | On screen | Tokens |
|---|---|---|
| Three-statement financial model, 5 forecast years, no screen picture | first row 6 s, complete 15 s | 5,900 |
| The same with a screen picture | first row 8 s, complete 13 s | 7,700 |
| The same, with one mistake that it corrected by itself | first row 7 s, complete 15 s | 15,600 |
| Word memo with a table (asked for one page, ran to 1¼) | complete 13 s | 5,300 |
| PowerPoint, 6 slides | complete 11 s | 5,300 |

GPT-6 Luna needed three rounds for the same financial model and still left errors.

| Part | Result |
|---|---|
| One ChatGPT round | 2 to 4 s of thinking, 1 to 4 s of acting |
| Picture and control list | 0.1 to 0.9 s |
| Speech | Words appear 1.5 to 2.5 s after they are said. The final text comes 1 to 3 s after letting go. Test recordings, not a live voice |
| Local model | 9 of 10 made-up requests chosen right; 5 to 10 s each on a real window; about 3.8 GB of memory |
| Idle | 0.7% CPU, 105 MB |
| Self-test, no AI | all checks passed |

Not tested: Outlook, Teams, Windows Settings, a second monitor, a live voice, a long day of use.

Lessons that cost time:

- ChatGPT gives places in pixels of the picture, even when told to use 0 to 1000. Using pixels halved the PowerPoint time.
- PowerPoint can miss a click that is pressed and released at once.
- Office shows a splash picture that looks like the new window. Wait for one that can be resized.
- The laptop's own noise and echo removal can cut speech to pieces. Record the unprocessed microphone.
- The Copilot key, set to act as right Ctrl, also repeats as F23 while it is held. That isn't another key.
- Typing into Excel cells lets its autocomplete change the words ("Revenue" became "Revenue growth").
- A `dynamic` Office object given to one of our own methods is never released, and Excel then stays in memory.
- A model can make a balance check show 0 by using equity as the balancing figure. Check the flows, not only the check row.
- A window can come forward by itself. Steps only run in the window they were meant for.

## 10. Version 0.2.0: the local model in charge

The old 2B model failed because it was asked to do everything at once. Now each job is small, and code does what must be right:

1. **Sort** (`Brain.cs`). Word rules first, then the model picks one kind of task from a fixed list.
2. **Make** (`Recipes.cs`). The model gives only words and choices. Code writes the formulas, and takes amounts straight from your sentence.
3. **Act on the screen** (`Brain.cs`). The model picks from the names of buttons and fields, at most five looks per request.
4. **Hand over** (`Addins.cs`). The request goes into the add-in pane. Its page is a separate browser window that Office lays over the pane, so it has to be looked for there.

Tasks stand in one line (`Jobs.cs`) because there is one mouse and one model. `Hands` pauses a task while the person uses the mouse or keyboard.

| Built-in model, 4B against 2B | 4B | 2B |
|---|---|---|
| Requests sorted right, model alone | 27 of 28 | 23 of 28 |
| Requests sorted right, with the word rules | 28 of 28 | not run |
| Screen actions chosen right | 9 of 9 | 7 of 9 |
| Writing | 10 tokens/s | 21 tokens/s |

| Task with the 4B, model already loaded | Time |
|---|---|
| Financial model, 3 linked statements | 6 to 11 s |
| Loan schedule | 4 to 9 s |
| Budget | 20 to 25 s |
| Table to fill in | 25 to 29 s |
| Memo, or 5 slides | 30 to 40 s |
| Press a button in a window | 7 to 17 s |

**0.2.1, measured on battery.** A list of 60 controls took the 4B 9.6 s for a step on the screen, most of it reading. `Controls.Brief` now sends the 24 that fit the request best: 4.4 s, 8 of 8 right. If none fits, it asks again with up to 90. General questions no longer look at the screen. gpt-oss-20b took 21 s for the same step with 60 controls, because it runs on the processor and thinks before each answer.

`Diary.cs` keeps a log of requests, replies and times if it is switched on.

Loading the model takes 10 to 28 s. It is unloaded after 20 quiet minutes.

Not tested: a full hand-over to the Claude add-in, because its pane asks for a log-in on this laptop; add-ins in Excel and Word; a long day of use.

## 11. Version 0.3.0: memory, honest failures, activity

**What went wrong before.** Outlook needs about 1.6 s to list its controls and got 1.2 s. The model then saw an empty list, made up a button, and the app said "Done". "Open Outlook" started the new Outlook beside the open classic one.

| Now | Where |
|---|---|
| A slow window gets 5 s, and a second reader waits for the same answer | `Controls.cs`, `Desktop.cs` |
| The model can only name buttons that are in the list. Without a list it can't click | `Brain.Act` |
| An open window is used before anything is started. What the person said wins, then classic Outlook, then what was learned | `Apps.Running` |
| Close buttons are hidden from the model and refused unless the request asks for it | `Controls.AsksToClose`, `Desktop.MayClose` |
| A last step that didn't run, or five looks without an end, is a failure | `Brain.DoAsync` |
| "Find Nadia's mails" goes through Outlook's own search, no model | `Mail.Wanted`, `Mail.Search` |

**Memory** (`Memory.cs`, `memory.json`). Only the person's own requests get in, never text from the screen, so a mail can't plant a note. A note with a word of its own fits when that word is said, others by shared words or the kind of task. At most four go along. Names go to the speech recognition as a hint.

**Activity** (`Track.cs`, `Activity.cs`, `ActivityWindow.cs`). Each task carries a track that follows it through threads. Models, tools, speech and waiting add their parts to it. Waiting is taken out of a tool's time. Building overlaps with writing, so the parts can add up to more than the whole.

**Pause** (`Hands.Hold`). Every click and every line of a file waits at the same gate. What the model is writing at that moment is still written, but not used until Continue.

| Tested on 31 December 2026 | Result |
|---|---|
| Rules, memory, activity, keys, tasks, without AI | 190 of 190 |
| Practice window with real mouse and keyboard | 25 of 25 |
| Requests sorted right | 28 of 28 |
| "Open Outlook and find mails from ..." in the open classic Outlook, with a made-up name | 0.8 s |
| Controls read in Outlook | 120, with the search field |
| A note about a GST column, then "make a tracker for our vendors" | The column is in the file |
| Pause and continue in a financial model | Waited, then finished |

Not tested: the speech hint with a real voice (test recordings had the names right with and without it), notes sent to ChatGPT or the Claude add-in, a long day of use.

## 12. Version 1.0.0: one setup file

| Change | Where |
|---|---|
| The setup holds llama.cpp too. The model is downloaded by the app, after the person agrees, and checked | `Airhand.iss`, `Welcome.cs`, `ModelsWindow.GetFirstAsync` |
| Without any model it still starts, does what needs none, and asks for the rest | `App.Greet`, `App.SortAsync` |
| The 4B with its picture part takes about 7 GB of memory while it is loaded [Measured] | `Local.cs` |

## 13. Version 1.1.0: it remembers, and it says when it isn't sure

**What went wrong before.** Asked "what did I tell you at the start, and what did you do?", 1.0.0 answered that it could only see the screen. Three causes: the model got earlier requests only when a word like "that" pointed to them, the memory kept the request but neither the steps nor the answer, and every question was treated as one about the screen.

| Now | Where |
|---|---|
| Each request is kept for 30 days with its answer, steps, file and end | `History.cs`, `history.jsonl` |
| Questions about the past never look at the screen. Most are answered from the record by code, in a few milliseconds. The rest go to the model with the fitting lines of the record | `History.Asks`, `Pick`, `Tell`, `Brain.RecallAsync` |
| "Why did you click X?" is answered by checking whether X had anything to do with the request. The model made up reasons | `History.Reason` |
| "Do it again" repeats, "no, the other one" is first written out as a whole request | `History.Again`, `Brain.ResolveAsync` |
| What comes up three times on two days is a habit | `Habits` |
| A search on a known site goes by its address, then the link whose name fits best | `Web.cs` |
| No typing after a click on a tab, button or link. A click that changed nothing is "not sure" | `Brain.Sensible`, `Brain.DoAsync` |

| New | How |
|---|---|
| Dictation (`Writing.cs`) | The same recogniser. Fillers and doubled words are taken out by code, so the meaning can't change |
| Other wording for selected text | UI Automation gives the selection, or Ctrl+C with the clipboard put back. Changed numbers are pointed out |
| Routines, reminders (`Routines.cs`) | Read by rules, not by the model, so a time is never guessed |
| Preview and show-me (`More.cs`, `Coach.cs`) | The steps come from splitting the sentence. Show-me watches for the click, the keys or the text |
| Private apps (`Private.cs`) | Checked before every look and every step, and painted black in pictures |
| Wake phrase (`Wake.cs`) | Windows' recogniser with a list of phrases instead of dictation, so other words never become text. The rest is checked by Whisper from the last 8 seconds in memory |
| Tasks from other tools (`Remote.cs`) | MCP over stdin, passed on through a named pipe that only the same Windows user can open. Each task needs an okay |

| Tested on 1 January 2027 | Result |
|---|---|
| Rules, history, habits, routines, times, dictation, MCP through a second process, without AI | 353 of 353 |
| The conversation that failed in 1.0.0, a day's history, rewording, with the 4B | 16 of 16. From the record under 0.1 s, with the model 2 to 15 s |
| Practice window with real mouse and keyboard | 25 of 25 |
| "Open YouTube in a browser and play the … video", in Edge | 4.5 s, no model. 1.0.0 clicked a browser tab and never got there |
| Preview with a spoken okay, dictation, rewording in place, routine, reminder, show-me, private app, on the real desktop | Each worked once |
| Wake phrase, 13 recordings of computer voices | 6 of 6 heard, 0 of 7 false |
| Waiting for the wake phrase with the real microphone | 0.33% of the processor |
| Update from 1.0.0 | Settings, notes and earlier requests kept |
| Requests sorted right, screen steps, sheet changes, as before | 28 of 28, 12 of 12, 3 of 3 |

A small model turned "we can't meet" into "is it possible to meet". Rewording now checks that a "not" survives, tries once more, and then points it out.

A model always picks something from the list. Asked for "Count up" in a window without it, it chose "New Tab" and the app said that it had worked. Now the name in the request is compared with the name of the control, and if they share no word, it asks first (`Brain.Named`, `Brain.Fits`).

Not tested: the wake phrase and dictation with many live voices, MCP from inside Claude Code or Codex, other browsers than Edge.

## Sources

- OpenAI: [Meet Skydive](https://openai.com/index/meet-skydive/), [Help Center](https://help.openai.com/en/articles/20001745-using-skydive-on-mac-and-windows), [Skydive docs](https://learn.chatgpt.com/docs/features/skydive), [Holiday promo](https://help.openai.com/en/articles/20001753-skydive-holiday-promo), [System card](https://deploymentsafety.openai.com/gpt-6-1-terra/skydive), [ChatGPT sign-in for apps](https://developers.openai.com/siwc/token-sharing-open-source/sign-in), [Computer use guide](https://developers.openai.com/api/docs/guides/tools-computer-use)
- Mac app teardown: [AY Automate](https://www.ayautomate.com/blog/openai-skydive)
- Clones: [Skyfall](https://github.com/PycKamil/skyfall), [Freefall](https://github.com/walidboulanouar/freefall), [Opensky](https://github.com/saadkamal/opensky)
- Live voice bug report: [openai/codex#53003](https://github.com/openai/codex/issues/53003)
