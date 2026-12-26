# Design notes

Harmony observes successful social interactions, completed tends and medical bills, eating while being fed by a carer, entry into a carrier's hands and joining an occupied bed. These are discrete acts. There is no movement hook, distance search or passive outdoor spread. Talking uses the game's successful social interaction as a proxy for conversation. A bed contact is checked on lying down, so a pair already asleep when the first case appears can still share room exposure.

The game supplies the disease, its age, symptoms, treatment, immunity and recovery. Contact Tracing passes whole-body diseases through the vanilla contraction factor and `HediffGiverUtility.TryApply`. It never chooses body parts. Organ diseases would need their own rules for missing parts and implants. At zero spread there are no new exposure rolls or contacts. Earlier traces and sources remain available. Full immunity can still give protection on recovery. The contact limits govern new spread. Storyteller rolls, scripted infections and their notifications remain under game control.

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

Automatic masks use normal outfit choices. The game checks which clothes the mask would replace. A swap must preserve active requirements the pawn already meets and keep better vacuum protection on maps with vacuum. Drafted pawns and those facing enemies won’t swap an armor helmet for a cloth mask. Manual orders are unrestricted.

The chance for one contact starts with the disease chance times the activity weight and the spread setting. Divide by `1 + 0.5 × (cases on this map − 1)` for that disease and by `1 + max(0, room cleanliness)`. Apply the Medicine reduction for tending and each side’s remaining mask risk. Clamp to 0–100% before multiplying by the game’s own chance to contract that disease.

## Cost, tracing and removal

A static map index follows hediff addition, removal, arrivals, departures and carrying. An empty index ends the tick check immediately. Direct acts look up their participants. One hourly pass groups cases by room for each disease. The source with the fewest transmissions gets the room roll. Both hourly samples must show a source outside isolation. Sampling misses short visits and can count people who leave and return between checks. Reloading starts a fresh interval. Continuous occupancy checks would require movement tracking.

The cap counts colonists on the map, including those being carried. Pickup and put-down briefly remove a patient from the index. The mod compares patient lists at the end of the tick so this does not restart clothing searches.

Each marked portion carries the cook's illness ID and outward mask rating at cooking time. Cooking and eating must both be indoors. Portions transfer through splits and partial merges. The cook must be on the eater’s map with the same active infection. Keeping that link lets meals share the cook’s limit of two transmissions.

One standard letter covers overlapping cases of a disease on a map. The original incident letter is reused. A visible case arriving independently gets a standard negative event letter. History keeps the letter while the outbreak lasts, even without a pin. If the letter is missing on load, a visible case can announce the outbreak again.

Tracing starts with the outbreak. Until the first letter, the map saves the latest contact tick per exposed person for each disease. The letter then saves that list. Selection checks the original map and skips people who have left, died or are being carried. No pre-outbreak social history is collected. Only infections spread by Contact Tracing have a known source.

Only simple values and collections of them are written under the existing illnesses, immunity records, meals, maps and letters. The game creates the disease and meal components from their definitions. The save contains no custom class names, letters or pawn references. Removing the mod drops tracking on the next save. Vanilla diseases and letters remain. Old letters keep the instructions for the missing contact button.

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
