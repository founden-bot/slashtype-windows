# Slashtype on the Microsoft Store: every field of the submission

App: MSIX, reserved name "Slashtype: Text Expander" (second reserved name "Slashtype"). Package: Slashtype-1.1.2.msix (release build-33) (neutral: one package for x64, x86 and Arm64). Microsoft signs it.

## Pricing and availability
Free. All markets. Discoverable in the Store. Release as soon as it passes certification. No trial, no add-ons.

## Properties
- Category: Productivity (no subcategory)
- Does the product access, collect or transmit personal information: Yes. Privacy policy: https://slashtype.co/legal/privacy
- Website: https://slashtype.co/windows
- Support contact: hello@slashtype.co
- Product declarations: check only "This product allows users to make purchases, but does not use the Microsoft Store commerce system" (the optional Personal library is sold on slashtype.co through Stripe, Store policy 10.8.1). Leave "Customers can install this app to alternate drives" as it is. It is not a game, uses no kernel driver and no NT service.
- System requirements: keyboard as minimum; nothing else.

## Age rating (IARC)
Category: Utility, productivity, communication or other. No violence, sexuality, language, controlled substances, gambling or user-to-user communication. Does not share the user's location. Digital purchases: yes (outside the Store). No unrestricted internet access or browser. Expected: 3+ / Everyone.

## Restricted capability: runFullTrust
Why: Slashtype is a desktop (Win32, .NET Framework 4.8) app. It watches for a keyword the person chose, such as /sig, with a low-level keyboard hook, and puts the snippet's text in through the clipboard and SendInput, in whichever desktop app is in front. These desktop APIs need full trust. Nothing typed is stored or sent.

## Store listing (English, United States)

### Description
Slashtype is a text expander for Windows. Type a short keyword such as /addr or /sig in any app, and it becomes the full text: your address, a signature, a support reply, a meeting link, a template you write ten times a day.

It works where you already type: mail, chat, documents, spreadsheets, code editors and every page in your browser. No account is needed to start: open it, change one of the three sample snippets and type its keyword anywhere.

HOW IT WORKS
• Write a snippet once: a keyword and its text, one line or a whole page.
• Type the keyword in any app. The text takes its place at once.
• Forgot a keyword? Press Ctrl+Alt+/ over any app, type a few letters and press Enter.

BRINGS OVER WHAT YOU HAVE
• The first time it opens, it looks for what you already have: Quick Parts in classic Outlook, AutoText in Word, and snippets in Beeftext, AutoHotkey or espanso. It brings over the ones you tick.
• TextExpander, aText and CSV exports come in as a file, in Settings.

MADE TO GET THE TEXT EXACTLY RIGHT
• Autocorrect, smart quotes and auto-indent do not change it, and a line break never sends a half-finished chat message.
• Dates and times fill themselves in: {date}, {time}, or in your own format, such as {date format="yyyy-MM-dd" offset="+3d"}.
• {clipboard} puts in what you copied, {cursor} leaves the cursor where you want it.
• Write [name] for what only you know: it is selected for you to type over, and Tab goes to the next blank.
• What you had copied comes back, and snippets stay out of the Win+V clipboard history.
• A keyword works only at the start of a word, so web addresses and file paths are left alone.

ONE LIBRARY ON EVERY COMPUTER (OPTIONAL)
Connect a free account and your snippets are kept online, where you can edit them in any browser. With the Personal library the same keywords work on up to five computers, Windows or Mac. Coming from TextExpander, Espanso, Beeftext, AutoHotkey or aText? Import your snippets on slashtype.co.

FREE, AND A FAIR PRICE FOR MORE
Free: 20 snippets on this PC, for as long as you like. Personal library: unlimited snippets on up to 5 computers, Windows or Mac, for $39 once or $24 a year, bought on slashtype.co.

WHAT IT READS
To notice a keyword, Slashtype looks at the keys you press and remembers the last 96 characters, in memory only. Nothing you type is stored or sent anywhere. Your snippets are kept on the PC encrypted for your Windows account.

### What's new in this version
The first version for Windows.

### Product features (one per line)
Type a keyword in any app and it becomes the full text
Quick Search over any app with Ctrl+Alt+/
Dates, times, copied text and cursor position fill themselves in
Autocorrect never changes your text
What you had copied comes back, and snippets stay out of clipboard history
Works without an account: 20 snippets free
Optional sync with Mac and browser
Imports from Outlook Quick Parts, TextExpander, Espanso, Beeftext, AutoHotkey, aText and CSV
Snippets kept encrypted on your PC
Runs natively on Intel, AMD and Arm PCs

### Short description
Type a short keyword such as /sig in any app and it becomes the full text: signatures, addresses, replies, templates and dates.

### Search terms (7)
text expander
snippets
autotext
text shortcuts
canned responses
text replacement
typing shortcuts

### Screenshots (desktop, 1920 x 1080, in this order, with captions)
01-type.png: Type a keyword and get the whole text, in any app
02-library.png: Everything you type often, one keyword away
03-search.png: Quick Search finds a snippet over any app
04-dates.png: Dates, times and copied text fill themselves in
05-library-everywhere.png: One library on your PC, Mac and iPhone

### Store logos
1:1 box art 1080 x 1080: logo-1080.png. App tile icon 300 x 300: logo-300.png. 2:3 poster art 720 x 1080: poster-720x1080.png.

### Copyright and publisher
Copyright: O-mega Enterprise, Inc. Developed by: O-mega Enterprise

## Notes for certification
No sign-in is needed to test. 1) Open Slashtype: three sample snippets are there. 2) Open Notepad and type /thanks: the last key turns it into "Thank you for your message. I'll get back to you today." 3) Type /today: today's date. 4) Press Ctrl+Alt+/ over Notepad, type "sig" and press Enter: the signature goes in. Closing the window leaves the app running beside the clock; right-click its icon there to quit. The keyboard hook only looks for the user's own keywords; nothing typed is stored or sent. "Unlimited snippets" and "Connect an account" open slashtype.co in the browser, where an optional purchase is made through Stripe; nothing in the app needs it. The app starts with Windows (startup task), which the user can switch off in Windows Settings.
