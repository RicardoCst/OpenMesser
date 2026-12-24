# Adding a language

A language is one file in the `lang` folder. The program finds it by itself: nothing in the code has to change.

## In the program

1. Choose *Tools > Add a language*. The program puts `template.json`, with every text in it, in your own folder
   (`Documents\OpenMesser\lang` on Windows, `~/.local/share/openmesser/lang` on Linux) and opens that folder.
2. Rename the file to the code of the language: `de.json`, `pt.json`, `pt-br.json`.
3. Open it in a text editor. Put the name of the language behind `"language"`, and translations between the empty
   quotes:

   ```json
   {
   "language": "Deutsch",
   "Connect": "Verbinden",
   "Codes: {0}, {1} fault codes, raw {2}": "",
   ```

4. Pick the language at the top right of the main window. Pick it again after a change: no restart needed.

You can stop at any point. A text without a translation is shown in English.

## Rules

- Don't change the English text on the left: the program looks texts up by it.
- Keep `{0}`, `{1}` and so on. The program fills them in, and you may put them in another order.
- Keep spaces at the start and end of a text, and `\n`, which starts a new line. Write a quote as `\"`.
- Save as UTF-8, which Notepad does by itself.
- A mistake can't break the program. A file that can't be read is left out and named in the log, and a text with
  damaged braces is shown in English.
- A file in your own folder wins from the program's file of the same name. That is how to improve an existing language.

A button with a long text gets smaller letters. If they get too small, use a shorter word.

## Sharing it

Put the file in `lang/` of the source and run:

```bash
python3 tools/langs.py          # adds texts that are missing, removes old ones, reports mistakes
```

`./run-tests.sh` checks every language file it finds. The build scripts copy the whole folder.

## What is not translated

The names of most values and settings and the texts of fault codes come from the car data (`packs/`, `zones.json`,
`dtc.json`), more than 30,000 of them, and stay English. The most common ones are in the language files:
`lang/car-words.txt` lists them. Add a line there and run `tools/langs.py` to make another one translatable.

## For developers

- Write the English text in the code: `Txt.T("Connect")`, or `Txt.F("Codes: {0}", n)` with values in it. Run
  `tools/langs.py` after adding or changing one.
- Texts in fixed lists are kept in English and translated when they are shown. `BLOCKS` in `tools/langs.py` says where
  those lists are.
- Never compare a translated text in code. Compare the English one (`PlainName`).
- `Texts.cs` has no windows in it, so another user interface can use the same files.
