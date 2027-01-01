# Design notes

Harmony observes successful social interactions, completed tends and medical bills, eating while being fed by a carer, entry into a carrier's hands and joining an occupied bed. These are discrete acts. There is no movement hook, distance search or passive outdoor spread. Talking uses the game's successful social interaction as a proxy for conversation. A bed contact is checked on lying down, so a pair already asleep when the first case appears can still share room exposure.

The game supplies the disease, its age, symptoms, treatment, immunity and recovery. Contact Tracing passes whole-body diseases through the vanilla contraction factor and `HediffGiverUtility.TryApply`. It never chooses body parts. Organ diseases would need their own rules for missing parts and implants. At zero spread there are no new exposure rolls or contacts. Earlier traces and sources remain available. Full immunity can still give protection on recovery. The contact limits govern new spread. Storyteller rolls, scripted infections and their notifications remain under game control, apart from the number of first patients below.

On home maps with spread on, a postfix on `ActualVictims` can shorten the list for the two Core human events. RimWorld’s first pick always stays first. **One person** takes just that pick. **Random** draws one, two or three (70, 22 and 8%) within a third of the colonists. The others come from the game’s own candidates who were near the first: their beds share a room that counts for room exposure, or the game’s social log has the two talking in the last day. A speech has its whole audience in one entry and does not count. That log holds the latest 150 entries and no places, so a chat outdoors counts and a large colony reaches back less than a day. Anyone with even partial protection stays out, and a protected first pick stays alone, so the letter names only people who fell ill. First patients have no known source. **As in the game** leaves the list and the random draws untouched.

## Extending the rules

See [ContactTracing_Rules](Defs/ContactTracing.xml) for chances and limits and [Masks.xml](Patches/Masks.xml) for the two mask ratings. The [patch](Patches/Diseases.xml) opts two hediffs into their matching incident rows. A mod loaded after Contact Tracing can instead add this entry to its own HediffDef's `modExtensions`. The disease must use HediffWithComps or a subclass. Its human disease incident must name that hediff in `diseaseIncident` and supply the allowed developmental stages. Omit `diseasePartsToAffect` for a whole-body disease. The example uses the flu values.

```xml
<li Class="ContactTracing.Transmission">
  <incident>MyDiseaseIncident</incident>
  <chance>0.08</chance>
  <days>3</days>
  <beforeSymptoms>true</beforeSymptoms>
</li>
```

An explicit mask rating wins. Otherwise only full helmets in ArmorHeadgear with a positive equipped offset in `gearStats` qualify. The best rating on each side applies once. The temperature enclosure check excludes outdoor rooms and doorways. Room exposure also requires a complete roof and closed doors.

Automatic masks use normal outfit choices. The game checks which clothes the mask would replace. A swap must preserve active requirements the pawn already meets and keep better vacuum protection on maps with vacuum. Drafted pawns and those facing enemies won’t swap an armor helmet for a mask outside ArmorHeadgear. The walk to a mask ends if this changes, or if the switch, the work or the outfit no longer asks for the mask. An outfit that bans a worn mask takes it off, in an outbreak too. It waits while there is another reason to keep the mask, such as tox gas, vacuum, a threat or a clothing requirement. A returned mask scores below everything for a day, or it would go straight back on an empty head. Manual orders are unrestricted.

The chance for one contact starts with the disease chance times the activity weight and the spread setting. Divide by `1 + 0.5 × (cases on this map − 1)` for that disease and by `1 + max(0, room cleanliness)`. Apply the Medicine reduction for tending and each side’s remaining mask risk. Clamp to 0–100% before multiplying by the game’s own chance to contract that disease.

## Cost, tracing and removal

A static map index follows hediff addition, removal, arrivals, departures and carrying. An empty index ends the tick check immediately. Direct acts look up their participants. One hourly pass groups cases by room for each disease. The source with the fewest transmissions gets the room roll. Both hourly samples must show a source outside isolation. Sampling misses short visits and can count people who leave and return between checks. Reloading starts a fresh interval. Continuous occupancy checks would require movement tracking.

The cap counts colonists on the map, including those being carried. Pickup and put-down briefly remove a patient from the index. The mod compares patient lists at the end of the tick so this does not restart clothing searches.

Each marked portion carries the cook's illness ID and outward mask rating at cooking time. Cooking and eating must both be indoors. Portions transfer through splits and partial merges. The cook must be on the eater’s map with the same active infection. Keeping that link lets meals share the cook’s limit of two transmissions. For one piece or several eaten at once, trace every cook on them and roll once per disease, for the highest chance after protection. Ties keep the first matching mark.

One standard letter covers overlapping cases of a disease on a map. The original incident letter is reused. A visible case arriving independently gets a standard negative event letter. History keeps the letter while the outbreak lasts, even without a pin. If the letter is missing on load, a visible case can announce the outbreak again.

Tracing starts with the outbreak. Until the first letter, the map saves the latest contact tick per exposed person for each disease. The letter then saves that list. Selection checks the original map and skips people who have left, died or are being carried. The mod collects no social history before an outbreak. Only infections spread by Contact Tracing have a known source.

For the lines, the same list also keeps who was near whom: the latest tick and the closest act per pair, four numbers each, saved while they count. An infection saves the ID of its source next to the name. `Lines.Around` turns both into at most 40 lines for the selected people: infections first, then the closest act, then the latest. A yellow line needs a visible illness of the source and a red one a visible illness of the target, so the map shows nothing that Health and the letter hide. One pair gets one line, and red wins. Drawing hangs on the game's own selection overlays. With nobody selected or the setting off it ends at the first check. Lines and rings follow the drawn position of a person, and dashes keep their length while somebody walks, so nothing jumps. Pairs are recorded either way, so turning it on shows contacts from before. Saves from before 0.2.1 have neither pairs nor IDs, and the mod does not guess them from names.

Only simple values and collections of them are written under the existing illnesses, immunity records, meals, maps and letters. The game creates the disease and meal components from their definitions. The save contains no custom class names, letters or pawn references. Removing the mod drops tracking on the next save. Vanilla diseases and letters remain. Old letters keep the instructions for the missing contact button.

## The demonstration

`Demo/` holds everything behind **Show me how it works**. The button works in the main menu only. It starts a new game on a 100 × 100 map with an empty storyteller. Its Harmony patches have an ID and a category of their own: they go on when it starts and come off when that game is disposed, so a normal game never carries them. It plays with its own copy of the settings.

A station names two people, places them (`Place`), says the chance (`Promise`), does the whole scene at once (`Act`) and lets the people do it (`Play`). `Promise` asks `Outbreak.Chance` and `Outbreak.Hourly`, the functions behind each roll. `Act` calls what the game calls in a colony: a chat, `DoTend`, a finished recipe and `Ingested`, or the hourly pass. The guide’s numbers are typed by hand in each station. A count takes every repetition, with a new seed, and its range is the exact binomial one with 1% outside. To add a station, add a class to `Station.All` and its texts.

Only an infection by the scene itself is a try. `Outbreak.Rolled` hands every roll to the runner, which compares source and act with the station’s `Ways` and keeps the list of tries (`Try`). Without the demonstration that hook is null. An infection or a cure from outside ends the scene without a verdict. So does a scene that cannot go on (`Stuck`): people sent away, drafted or without a way. Nobody’s work is done for them. A count stops and is dropped when the chance changes on the way. An error ends its scene and leaves the others alone. While hours pass in a moment, `Demo.Silent` holds back the letters, and the map keeps the contacts until one may come.

## Three days of flu on paper

For the calculation below, start each day with total cases C and new sources N. For each of those N sources in sequence, start successes at zero. For each listed act with adjusted first-case probability p, move fraction p / (1 + 0.5 × (C − 1)) of that outcome's probability to C + 1 and one more success. Leave the remainder in place. Stop that source at two successes and all sources at the cap. The increase in C becomes tomorrow's N. The table averages C over those branches. This is a fixed contact schedule, with no simulation of jobs or recovery.

Expected total sick, including one starting case. Nobody recovers. Each new case has one day of contacts, starting the next day for secondary cases, then rests alone. Each act reaches a susceptible person until a limit stops it. Normal setting, no prior immunity.

| Colonists | Cap | Without isolation, days 1 / 2 / 3 | Isolated, days 1 / 2 / 3 |
|---:|---:|---|---|
| 3 | 2 | 1.546 / 1.546 / 1.546 | 1.061 / 1.061 / 1.061 |
| 8 | 2 | 1.546 / 1.546 / 1.546 | 1.061 / 1.061 / 1.061 |
| 15 | 5 | 1.670 / 1.955 / 2.033 | 1.062 / 1.065 / 1.065 |
| 30 | 10 | 1.670 / 1.957 / 2.049 | 1.062 / 1.065 / 1.065 |

In order, allow two level-10 tends, one feed, one shared bed, four meals, four talks and eight room rolls in separate patient rooms at cleanliness 0. Isolation keeps just the tends and feed, with masked carers and cleanliness 0.6. For 3 or more colonists, the chance of any spread is **1 − .94⁶ × .92 × .84 × .98⁴ × .99⁸ = 54.6%**, or **1 − .98125² × .975 = 6.1%** isolated. For the means, split each outcome into success and failure at each act, update the case count immediately and stop at either limit.
