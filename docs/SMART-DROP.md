# Smart Drop — luck-biased letter spawning

This document explains how TIARA decides *which letters fall from the top*. It covers
the research that shaped the design, the algorithm itself, its performance budget, and
the safeguards that keep the biased game fun to play.

The goal: most turns should leave the player with **many findable words, including long
(6+) and winding ones — even on a 4×4 board** — instead of the rare accidents pure
random drops produce. A single **luck** parameter (0…1, adjustable live in-game)
blends between "honest random" and "maximally helpful board".

---

## 1. Research summary (what shaped the design)

| Finding | Source | How it is used here |
|---|---|---|
| The offline gold standard for "board with the most words" is local search (hill-climbing / GA / annealing): score a candidate board with a fast trie solver, mutate, keep improvements | [Generating Boggle Boards with Genetics](https://zwickypedia.com/2016/12/16/genetic_boggle/), [jbarrow/gboggle](https://github.com/jbarrow/gboggle), [danvk: the globally optimal Boggle board](https://www.danvk.org/2025/04/23/boggle-solved.html), [arXiv 2507.02117](https://arxiv.org/abs/2507.02117) | Full hill-climbing needs hundreds of solver runs (seconds). We keep its *fitness idea* — "count of findable words, weighted by length" — as the scoring function, but reach a good board **constructively** in one pass so the interactive budget (≤100 ms) holds. |
| A fast, trie-pruned DFS solver is the key enabler of any board-quality work | [Solving Boggle boards at scale](https://blog.niallconnaughton.com/2015/12/10/solving-boggle-boards-at-scale/) | Our candidate search is a trie-pruned DFS over the board in which the **empty cells are wildcards** — it finds every word the incoming letters *could* complete (this includes "substitution": existing letters stay, holes take the word's remaining letters). |
| Letter distributions designed for playability (not raw corpus frequency) keep draws workable; Scrabble's ~40 % vowel share ("4:3 consonant:vowel") is the classic anchor; rare letters appear at weight 1 of ~100 | [Scrabble letter distributions (Wikipedia)](https://en.wikipedia.org/wiki/Scrabble_letter_distributions), [Better Letter Distributions for Word Games](https://george.mand.is/2018/12/better-letter-distributions-for-word-games/), [Rewordable analysis](https://posts.decontextualize.com/rewordable-versus/) | The new letter bag: English frequencies ×5, vowels ≈ 40 %, and Q/J/Z/X at weight 1 of 467 (~0.2 % each — "incredibly rare", the user's requirement) so they essentially never stall a column. |
| Bias in puzzle games stays fun only when the random base is preserved: variety, unique situations, and no perceptible "script" | [Design Analysis of Match-3 Games](https://medium.com/design-bootcamp/design-analysis-of-match-3-games-fb63879ecd8f), [player-perception discussions](https://www.quora.com/Do-match-3-style-mobile-video-games-have-algorithms-in-place-that-will-make-you-lose-for-whatever-reason-be-it-if-youre-not-buying-in-app-purchases-youre-winning-too-much-because-youre-too-good-etc), [difficulty modelling](https://arxiv.org/html/2401.17436v1) | Luck is a *blend*, never a switch: soft-max sampling (temperature rises as luck falls), a per-session "recent words" penalty that forbids replaying the same words, and the n-gram filler (a statistical model, not a dictionary lookup) keeps non-template letters varied. |

**Why not** plain alternatives:

- *Pure random* (luck 0 today): a 6-letter word on a 4×4 board is a rare accident — the original complaint.
- *Full hill-climb per spawn*: best quality, but each solver pass over a 100k-word trie costs more than the whole 100 ms budget; only viable offline.
- *Dictionary-letter frequency only*: raises average word count slightly, does not *create* long words — long words need deliberate placement.

The hybrid below gets most of the hill-climb's benefit at interactive speed: it **places
real words through the falling cells** (constructive), then **fills the rest with an
n-gram model** (statistical), and **verifies nothing silently breaks**.

---

## 2. Where it runs

```
player clears a word
   → tiles removed
   → gravity (holes are now the top of each column)
   → SPAWN  ◄── SmartDropPlanner chooses every falling letter (this doc)
   → optional bottom-row reroll (one tile re-lettered, heuristic — §6)
```

The planner lives in `Tiara.Core` (`SmartDropPlanner.cs`), is UI-free and event-log
compatible, and is shared by both engines (`GameEngine`, `WordTrailEngine`) — the same
code later serves an Android view unchanged. The rules the planner must honor
(diagonals on/off, bend limit, minimum word length) are passed in per call, so the
placed words are findable *under the rules the player is actually playing*.

---

## 3. The letter bag

`LetterBag` keeps the config format (a string where each occurrence is one weight slot)
but ships a remade default: English letter frequencies ×5 with vowels ≈ 40 % and the
stalling letters damped:

| E56 A42 I38 O38 N33 T33 S28 R28 L26 | C19 D16 U15 M13 P13 H12 G10 B10 | F7 Y9 W8 K5 V4 | **X1 Z1 J1 Q1** |

- sampling is a uniform roll over the weight slots — the exact legacy mechanic, so
  `luck = 0` is *bit-identical* to the old game for a given seed;
- Q, J, Z, X together are ≈ 0.85 % of draws — they can still appear (variety, rare
  high-value plays) but will not colonize a board.

## 4. The n-gram model

`NGramModel` builds a popularity-weighted bigram/unigram table from the game
dictionary at load time (one pass, ~30 ms for 100k words). It never decides words by
itself — it scores and samples *letter contexts*:

```
score(letter at hole) = Σ over 8 neighbours  w_dir · [ logP(neighbour→letter) + logP(letter→neighbour) ]
                        + 0.4 · logP_anywhere(letter) + 0.3 · log(bagWeight(letter))
```

(orthogonal neighbours weight 1.0, diagonals 0.6; probabilities add-α smoothed).
This is what fills every hole not used by a word template: letters that *look like*
language (TH-, -ING, vowels between consonants) instead of alphabet soup, without
ever repeating the same dictionary word.

## 5. Spawn planning — the core algorithm

`SmartDropPlanner.PlanSpawn(board, context)` returns one letter per hole. Steps:

1. **Luck 0 short-circuit.** `luck ≤ 0` → pure bag draws (legacy behavior, legacy
   determinism). The engine also keeps its original spawn loop for this case.
2. **Attempt gate.** Template placement is attempted with probability
   `min(1, 1.7 × luck)` — below ~0.6 luck the board is only *sometimes* helped, so
   low-luck games keep their scrappy, accidental character.
3. **Wildcard word search.** A single trie-pruned DFS over the whole board in which
   hole cells branch over **all children of the current trie node** (any letter the
   dictionary still allows) while occupied cells consume their fixed letter. Path
   rules (bends ≤ limit, diagonals flag, no revisits) match the live game rules, so
   every candidate is a word the player could really trace once the letters land.
   A candidate must cover ≥ 1 hole; words that mostly exist already ("substitutions",
   e.g. `STR_NG` + G) score nearly as well as fresh placements. The search is bounded
   by a deterministic **node budget** (300k trie-steps ≈ worst tens of ms), so a 7×7
   refill never stalls the game; longer quests (up to 15 letters) use the same budget
   and simply stop when it is spent.
4. **Candidate scoring** (the fitness function, Boggle-style but per-word):

   ```
   score = len^2.6 · popularity(rank) · (0.45 + 0.55·fractionOfNewLetters) · repeatPenalty
   popularity(rank) = 1 / (1 + rank/2500)        (rank = frequency position in the list)
   repeatPenalty = 0.12 if the word was placed/played in this session's last 64 words
   ```

   Length dominates (a 9-letter word outscores ~6 six-letter words), popularity keeps
   placed words *recognizable*, and the recency penalty is the anti-repetition guard.
5. **Soft-max selection by luck.** Candidates are sorted and sampled with temperature
   `T = 0.05 + 0.6·(1−luck)`: luck 1 ≈ argmax among near-ties (still random between
   equals), luck 0.3 spreads mass over the top couple dozen. This single knob is what
   makes the bias *feel* like luck rather than a script.
6. **Repeat.** While holes remain and fewer than 2 words were placed (and the gate
   roll passes again), the search reruns with placed letters treated as fixed — two
   intersecting words is the sweet spot for "winding" positions.
7. **N-gram filler.** Remaining holes are filled by sampling bag letters and keeping
   one with probability sharpened by luck (greed `= luck`).
8. **Multi-start.** On small boards (≤ 6) at luck ≥ 0.5 the whole plan runs twice and
   the higher-scoring plan (sum of placement + filler scores) wins — cheap insurance
   against a bad first softmax draw.

**Initial boards** use the constructive direction (word-first, since a fresh board is
all holes and the wildcard search would explode): sample a word by
length^luck-biased length and popularity, find a random compatible path under the
game's path rules, lay it down, repeat `round(0.6·N·luck)` times, then fill the rest
with the n-gram filler. The engines' existing solvability retry then almost always
succeeds on attempt 1.

## 6. Bottom-row reroll (the redesigned aging mutation)

The old "aging" rule (a random over-frequent letter mutates randomly) is replaced when
`mutationMode = smart` (new default; `random` keeps the old rule, `none` disables):

1. For each bottom-row cell, one wildcard DFS anchored at that cell computes, per
   replacement letter, the best word traceable *through* it, and (fixed-letter pass)
   how many traceable words the current letter participates in.
2. Net gain = best created-word score − broken-words score; the (cell, letter) pair is
   soft-max sampled by luck, always changing the letter.
3. Falls back to the best n-gram-context letter when no word is creatable — the reroll
   never *worsens* the board knowingly, and is a separate toggle precisely because it
   stacks with drop luck (two bias sources; players who want drops-only turn it off).

## 7. Luck curve — what the slider does

| luck | templates | filler | reroll | seeding | character |
|---|---|---|---|---|---|
| 0.0 | never | bag random | random-agnostic | pure random | honest scrappy game |
| 0.3 | ~50 % of refills, softer choice | mild n-gram lean | mild | 0–1 words | "feels lucky" |
| 0.5 (default) | usually, 1 word | n-gram clear | smart | 1–2 words | balanced |
| 0.8+ | always, up to 2 words, long-biased | sharp | smart, sharp | 2–5 words | generous |
| 1.0 | always, argmax-ish, seeks 6–15 | sharpest | smart | max | "the board wants to be solved" |

`luck` is a live engine property (`GameEngine.Luck` / `WordTrailEngine.Luck`): the UI
slider writes it between moves; no restart, no recomposition.

## 8. Performance & determinism

- **Budgets, not clocks** (normal path): wildcard search ≤ 300k trie-steps, reroll
  ≤ 240k, seed-path tries ≤ 60 starts per word. Deterministically-reachable budgets
  mean a seeded replay produces identical boards (no Stopwatch in the algorithm).
- Verified by `tools/Tiara.Bench` (`smartdrop` group, 72k-word dictionary, luck 1):

  | case | min | median | max | quality |
  |---|---|---|---|---|
  | 7×7 refill, 6-letter benchmark (budget 100 ms) | 2.6 ms | 7.1 ms | 12.9 ms | 6+ word in 30/30 refills, longest 11 |
  | 7×7 refill, 15-letter hunt (budget 1 s) | 1.3 ms | 2.7 ms | 3.6 ms | 6+ word in 20/20 refills |
  | 4×4 refill, 15-letter hunt | 1.0 ms | 1.9 ms | 19.1 ms | 6+ word in 40/40 refills, longest 9 |
  | 8×8 initial seeding | 0.1 ms | 0.15 ms | 3.4 ms | 16-letter word placed |

- Dictionary build for the 72k list is ~150 ms one-time (async behind the startup
  screen); each engine builds its planner (rank map + n-gram model) once, ~100 ms.
- All randomness flows through the engine's seeded `IRandom` — one source, reproducible.
- `luck ≤ 0` keeps the *original* spawn/mutation code paths (bit-identical replays of
  pre-smart-drop games).

## 9. Fun safeguards (why this won't feel rigged *in the good direction*)

- **Anti-repetition:** the last 64 placed/played words are penalized ×0.12 — the
  planner physically cannot spam the same word every refill.
- **Variety:** soft-max temperature, randomized path/word sampling at seed time, and
  the n-gram filler (sampling, not argmax, below luck 1) keep every board different.
- **Room to work:** at most 2 template words per refill — the player still assembles
  the board's story; substitutions (`STR_NG`) make the player feel clever, not the game.
- **Honest floor:** luck 0 is exactly the old game; every intermediate value is a
  smooth blend, never a different game.
