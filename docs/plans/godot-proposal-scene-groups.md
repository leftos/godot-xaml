# Notes for a Godot proposal: a scene-groups hook for custom loaders

For GXAML-159 (Propose a scene-groups hook for custom loaders to Godot). These are facts and links for the owner to write a proposal from. This text is not to be posted: Godot's rules forbid it.

## The rules

- [godot-proposals](https://github.com/godotengine/godot-proposals#rules-for-proposal-issues), rule 2: "Use your own words. You are not allowed to use AI / an LLM to write your proposal." A proposal that breaks a rule is closed.
- [Contribution rules](https://contributing.godotengine.org/en/latest/development/contribution_rules.html#ai-assisted-contributions): no AI-generated text in any GitHub conversation there, and no substantial AI-written code in a pull request.
- One feature per proposal, search first, and name the workarounds tried. The form asks for the problem or limitation, then the proposed improvement.

## The problem

- `EditorFileSystem::_update_scene_groups` calls `PackedScene::get_scene_groups` on the main thread for every scene when the groups cache is missing, and later for each scene a scan finds changed, or that is saved or passed to `update_file`.
- `get_scene_groups` reads a file as text only when its extension is exactly `tscn`. Any other scene is loaded in full, unless it is already in the resource cache. The same holds in 4.7.2, 4.8 and master.
- Measured on 4.7.2: 1000 `.xscn` took about 6.7 s against 0.46 s as `.tscn`, about fifteen times, in a headless replay of the same calls; 200 scenes in the editor took about 2.5 s against 50 ms, about fifty times. The two ratios differ, so measure again before quoting one.
- 92% of the 6.7 s was inside the loader's `_load`.

## Workarounds that do not work

- `ResourceFormatLoader` has no virtual about groups, and the `ProjectSettings` methods that fill the cache are not bound.
- Writing `scene_groups_cache.cfg` from the addon breaks renaming and removing a global group.
- Returning a groups-only stub from `_load` leaks the stub into the resource cache.

## A shape that fits the engine

- One optional virtual on `ResourceFormatLoader` that takes a path and returns the group names, asked just before the full load.
- `_get_classes_used` is the pattern: `GDVIRTUAL_CALL` returns false when a loader does not override the method, which means "no answer", so the full load follows. An empty array means "no groups".
- Open choice: with a `PackedStringArray` a loader cannot decline a single file. A `Variant` whose null means "load it" could, but departs from that pattern.

## Related

- [godot#89516](https://github.com/godotengine/godot/issues/89516), open: slow scene-group caching. One item asks to fetch groups without a full load; it names no loader hook. The nearest existing report.
- [godot PR #91980](https://github.com/godotengine/godot/pull/91980), merged: stopped needless group updates at each project open.
- [godot#77397](https://github.com/godotengine/godot/issues/77397), open: another custom scene format blocked by hardcoded extensions.
- [godot-proposals#2772](https://github.com/godotengine/godot-proposals/issues/2772), open: expose the loader's `exists` virtual, a precedent for a loader hook.
- [godot-proposals discussion #14925](https://github.com/godotengine/godot-proposals/discussions/14925), open: asks for XAML scene support; the replies suggested an addon.
