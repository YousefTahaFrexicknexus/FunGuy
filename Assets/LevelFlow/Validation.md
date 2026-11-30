# Validation

Validated on 25 October 2026 with Unity 6000.3.13f1 on Windows.

**16 passed, 0 failed.** All tool scripts compiled and the UXML/USS imported without tool errors or warnings.

The checks exercised real Unity scenes, prefab assets, Undo/Redo, and the editor window in a disposable project.

- PASS: Keyword, case, inactive objects, tags, and asset exclusion
- PASS: Exact prefab, variant family, and nested prefab roots
- PASS: Replacement preserves parent, scene, order, values, and connection
- PASS: Replacement identity and each per-channel value source
- PASS: Replacement batch undo and redo
- PASS: Inherited prefab child replacement is rejected unchanged
- PASS: Inherited child inside an added nested prefab is protected
- PASS: Invalid replacement pool fails before any mutation
- PASS: Selected ancestor and descendant collapse to one target
- PASS: Shuffle preserves all property multisets
- PASS: Shuffle leaves unchecked properties unchanged
- PASS: Randomize vectors stay inside bounds
- PASS: Uniform random scale preserves disabled channels
- PASS: Modified prefab transform persists after scene reload
- PASS: Prefab Mode scope, root protection, and cycle protection
- PASS: Editor window layout, tabs, inputs, and selection

Compatibility target: Unity 2022.3 LTS and newer. Unity 2022.3 was not installed, so it was not executed directly. UI interactions were checked in batch mode; a manual visual review was not performed.
