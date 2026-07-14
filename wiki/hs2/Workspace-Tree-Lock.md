# Workspace Tree Lock

**DLL:** `HS2Sandbox.WorkspaceTreeLock.dll` · **GUID:** `com.hs2.sandbox.workspacetreelock` · **Game:** HS2 only

In the Studio **object/workspace tree**, **middle-click** a nested row to **pin** it. Pinned rows stay visible when parent groups collapse (cyan border). Middle-click again to unpin.

## Table of contents

1. [Usage](#usage)
2. [How it works](#how-it-works)
3. [Typical use](#typical-use)
4. [Configuration](#configuration)
5. [Troubleshooting](#troubleshooting)

## Usage

1. Install the module (no icon needed)
2. In the workspace tree, find a nested item you use often
3. **Middle-click** the row → pinned (cyan border)
4. **Middle-click** again → unpinned

## How it works

- Harmony patches on `TreeNodeObject` visibility helpers
- Input via `WorkspaceTreeLockInput` (mouse button 2 = middle click)
- Registry tracks pinned node IDs across collapse/expand

Harmony ID: `com.hs2.sandbox.workspacetreelock`

## Typical use

Pin deep workspace items (characters, items, cameras) you need to reach often so collapsing the tree does not hide them.

## Window position persistence

The Studio **workspace window** position is remembered across sessions. Drag the window where you want it; the module saves its `anchoredPosition` and restores it automatically the next time Studio opens, so you no longer have to re-position it every launch.

- Saved under config section `Workspace Window` → `Position` (as `"x,y"`).
- Managed automatically; only edit the value by hand if the window ends up off-screen (e.g. after a resolution change).

## Configuration

No user config beyond standard BepInEx plugin entry. Middle-click is not rebindable. The workspace window position is stored automatically (see above).

## Troubleshooting

| Issue | Fix |
|-------|-----|
| Pin ignored | Use middle-click on a **nested** row |
| Broken after game update | Harmony targets may need update — report issue |

---

**Navigation:** [← Son Scale](Son-Scale) · **Workspace Tree Lock** · [Next: Notebook →](Notebook)
