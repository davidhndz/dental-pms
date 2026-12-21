# Showing a real scan in the demo

The repository ships no intraoral scans. To show one:

1. Export a full-arch scan from the scanner as **STL**, **PLY** (keeps colour) or **OBJ**, up to 50 MB. Use only a scan you are allowed to show, ideally a model or a consenting volunteer, never a real patient's file in a public demo.
2. Sign in as `provider`, open a demo patient, choose the **3D scan** tab and upload the file. Pick **Upper** or **Lower** if you know it.
3. Press **Mark finding**, click the tooth, choose the tooth number (universal 1 to 32), the condition and surfaces, and optionally **Chairside crown or bridge** as the treatment. Save.
4. Press **Prepare presentation**, then **Build presentation**, read the wording, and **Approve and present to patient**.

## Using Claude for the wording

Create `.env` next to `compose.yaml` (git ignores it) with:

```
PMS_ANTHROPIC_API_KEY=your-key
# optional: PMS_AGENT=template keeps Claude off even with a key
# optional: PMS_AGENT_MODEL=claude-haiku-5-5 (presentations, Sonnet by default)
# optional: PMS_AGENTS_MODEL=claude-sonnet-5-5 (texts and failed prints, Haiku by default)
```

Rebuild the stack. `/health/ready` then reports `anthropic (claude-sonnet-5-5)`. Without a key, or if a draft fails the number check, the standard wording is used and the presentation says why.
