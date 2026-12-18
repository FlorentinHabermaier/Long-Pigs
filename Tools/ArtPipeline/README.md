# Art-Pipeline (Konzeptbilder mit Codex)

1. `prompts.tsv`: eine Zeile pro Asset (Id, Motiv, Dateiname). Motiv hier ändern.
2. `./gen_concept.sh <Id>` erzeugt `Art/Concepts/<Id>.png` über `codex exec` (Bildgenerierung von OpenAI).
   Referenzen: `Docs/UI/design/UI - Interaction.png` (Stil) und `Art/Previews/<Id>.png` (Form, falls vorhanden).
   Alle auf einmal: `for id in $(cut -f1 prompts.tsv); do ./gen_concept.sh $id & done; wait`
3. Voraussetzung: `codex login`. Log pro Asset: `Art/Concepts/.<Id>.log`.
4. Nächster Schritt (offen): Bild → 3D-Modell → Blender-Aufbereitung → `Assets/Resources/Models/<Id>.fbx`.
