# Step 26 — Smart Drop & Luck (branch `word-trail`)

**Depends on:** steps 01–25. **Goal:** falling letters stop being pure random — a
luck-biased planner refills boards with many findable, long (6+) and winding words
(even on 4×4), a live `luck` slider (0…1) blends between honest random and maximal
bias, the aging mutation becomes an optional smart bottom-row reroll, the letter bag
is remade (rare letters incredibly rare), and the dictionary grows toward 100k common
words. Full design, research and measured numbers: `docs/SMART-DROP.md`.

## Deliverables

1. **Letter bag** (`LetterBag`): multiset string = weight slots (draw = uniform slot
   roll, bit-identical to the legacy spawn). Default: English ×5, ≈40 % vowels,
   Q/J/Z/X at 1/467 each. `GameConfig.Letters` default swapped; config JSON updated.
2. **N-gram model** (`NGramModel`): popularity-weighted unigram/bigram log-probs from
   the dictionary; scores letter contexts for the filler and the reroll fallback.
3. **Planner** (`SmartDropPlanner`), one instance per engine:
   - `PlanSpawn` — wildcard trie-DFS over the board (holes branch over allowed trie
     children; fixed letters consume theirs; game path rules enforced) enumerates every
     word the refill could complete; candidates deduped by word, scored
     (`len^2.6 · popularity · newness · repeatPenalty`), soft-max sampled at a
     luck-temperature; up to 2 placements per refill; remaining holes n-gram filled;
     small-board multi-start. Luck 0 = legacy bag draws.
   - `PlanBoardLetters` — seeded starts: word-first randomized placement
     (`round(0.6·N·luck)` words, luck-biased length, bag-spellable only) + filler.
   - `PlanBottomRowReroll` — per bottom cell: anchored created-vs-broken search, net
     gain soft-max by luck; n-gram fallback; never breaks a word for nothing.
   - Anti-repetition LRU (64 words) fed by placements and played words.
4. **Engines**: `Luck` and `MutationMode` as live properties (UI slider writes them
   mid-game); `MutationMode` enum {None, Random, SmartBottomRow}, default Smart;
   seeded generation at luck > 0; luck 0 keeps the exact legacy paths.
5. **Dictionary**: game list regenerated from en_full ∩ hunspell-expanded lowercase
   stems (names structurally excluded, profanity blocklist), capped 100k → **72,303
   words**, frequency-ranked (feeds popularity + n-grams). `make-wordlist.ps1` gains
   `-TopWords`; DictionaryServiceTests contract updated.
6. **UI**: MainWindow luck slider + "Bottom-row boost" toggle (live, no restart);
   Settings gains Luck + mutation-mode fields; How-to-Play updated.
7. **Bench**: `smartdrop` group — 7×7 6-letter benchmark (median ≈7 ms ≪ 100 ms
   budget), 15-letter hunts (≤20 ms ≪ 1 s), 4×4 quality (6+ word in 40/40), 8×8
   seeding (16-letter word placed).

## Verification

`dotnet test` → 174/174 (22 new SmartDrop tests: bag distribution/rarity, n-gram
ordering, luck-0 legacy parity, high-luck long-word placement on 4×4, straight-only
rule respect, anti-repetition variety, seeding quality, reroll completion/refusal,
engine integration, live luck, mutation modes, seeded reproducibility, config
round-trip). Bench numbers above from `dotnet run -c Release --project
tools/Tiara.Bench/Tiara.Bench.csproj smartdrop`.
