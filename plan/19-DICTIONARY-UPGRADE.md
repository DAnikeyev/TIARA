# Step 19 — Dictionary Upgrade: Game-Grade Word List (bigger, popular, no proper names)

**Depends on:** Step 18. **Goal:** replace the tiny 9.3k default (which contains "ohio" yet lacks
"tiara") with a much larger, game-appropriate list: common English words, ranked by real
usage, with geographical/personal proper names structurally excluded.

## Requirements (user's words, made concrete)

1. **Way more words**: target **30,000–60,000** entries (hard floor 25,000; justify the final size).
2. **Popular words**: frequency-derived (corpus/subtitle frequency), not obscure dictionary filler — "tiara", "laser", "crane" MUST be in.
3. **No proper names** — geographical ("ohio", "texas", "london", "paris") and personal ("john", "mary") MUST be out. Structural exclusion preferred over a hand blacklist.

## Recommended pipeline (verify empirically; adapt if a source is unavailable)

- **Popularity**: `hermitdave/FrequencyWords` `content/2018/en/en_50k.txt` (OpenSubtitles 50k, `word count` lines) — download via curl.
- **Validity + name exclusion**: a hunspell English `.dic` (e.g. the `hunspell`/LibreOffice en_US dictionary on GitHub) — keep only **lowercase** entries (proper nouns are stored capitalized in hunspell, so this structurally drops them); strip affix flags after `/`.
- Final list = frequency list (a–z only) ∩ hunspell lowercase entries, in frequency order. The double filter kills both junk and names while keeping common words big enough to include "tiara".
- Fallback strategies if a source fails: wordfreq-style lists, SCOWL (check whether the prebuilt variants exclude names), google books ngrams. Whatever the source set, the spot checks below decide acceptance, not the source.
- Manual sanity additions allowed for a handful of game-obvious gaps (document any).

## Tasks

1. Build `data/words-game.txt` (one lowercase a–z word per line, frequency order) per the pipeline; **commit it**.
2. **Make it the default**: `GameConfig.WordListPath` default → `data/words-game.txt`; update `data/gameconfig.default.json`; update `docs/TECHNICAL_PLAN.md` (Dictionary section) in the same commit.
3. **Migration** in `AppConfigLoader`: an effective/user config whose `wordListPath` equals the legacy default `data/words-10k.txt` (exact string) is treated as "not customized" and resolves to the new default; anything else (words-full, custom path) is respected as-is. Document in the loader's XML docs.
4. **tools/make-wordlist.ps1**: regenerate `words-game.txt` from the sources (download-if-missing, byte-identical output, documented usage); keep or adapt the legacy words-10k generation (your choice — document it).
5. Keep `data/words-10k.txt` and `data/words-full.txt` committed and selectable in Settings (tests still reference them).
6. **Tests**: update any default-path assertions to the new default; keep the suite green; add/adjust a dictionary test if meaningful (e.g. DictionaryService loads words-game.txt with the expected count from the file). Watch the perf smoke test (bigger trie — it must still meet its <500 ms budget; if not, re-tune the budget with justification).

## Checkpoint

- `dotnet build Tiara.sln` → 0 errors; `dotnet test` → all green.
- `wc -l data/words-game.txt` in [30k, 60k] (or ≥ 25k with justification).
- Spot checks: `tiara`, `laser`, `crane`, `tools`, `stone` present; `ohio`, `texas`, `london`, `paris`, `john`, `mary` absent.
- Regeneration: the updated script reproduces `data/words-game.txt` byte-identically.
- Headless harness (temporary, outside repo, deleted; %AppData% moved aside and restored — step-17/18 lesson): fresh start resolves the new dictionary (title count matches the file); a user config pinned to the legacy default migrates to the new default; a config pointing at `words-full.txt` keeps it; Settings can still switch lists; trie build + first move still fast.

Commit: `step 19: game-grade dictionary`
