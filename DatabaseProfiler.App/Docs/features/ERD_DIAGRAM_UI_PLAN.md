# ERD Diagram UI - Planning and Implementation Document

## Overview

This document defines the planned feature for rendering an interactive Entity-Relationship Diagram (ERD) in the web UI.

**Status:** Planning complete, implementation not started.

The ERD UI will let users:
1. Select schemas
2. Select tables
3. Render a visual ERD
4. Control spacing/layout behavior
5. Use auto/manual arrangement options
6. Print or export using standard paper-size formats

---

## Goals

1. Provide a visual ERD page that is fast, legible, and useful for exploration.
2. Reuse existing session workflow patterns (connection, database, schema scope).
3. Keep provider-native discovery/query behavior in backend services.
4. Preserve accessibility (ADA/WCAG-friendly contrast, keyboard support, non-color cues).
5. Support print/export outputs suitable for common document standards.

---

## Non-Goals (Initial Delivery)

1. Real-time collaborative diagram editing.
2. Full CAD-like diagram tooling.
3. Provider-specific layout engines per database type.
4. AI-generated relationship inference beyond existing discovery services.

---

## Confirmed Decisions (Agreed Baseline)

1. **Rendering stack:** SVG-first.
2. **Visual theme behavior:** ERD visualization follows the user-selected app theme (including dark theme styling).
3. **PDF/export path:** Browser print pipeline, with explicit controls for:
   - page size (A4, A3, Letter, Legal, Tabloid),
   - orientation,
   - scaling (Fit to page, Fit width, 100%).
4. **Manual layout persistence:** Per-user saved layouts, scoped by user + database + schema scope.
5. **Large diagrams:** Warn + staged rendering.
6. **Multi-page output rule:** Never split a table box across page boundaries.
7. **Overview mode:** Include a "mile-high" overview (bird's-eye navigation) in later phase.
8. **Default first-render layout:** Auto choose by diagram shape (top-down vs left-to-right), with user override.
9. **Text annotations:** Users can add text annotations to diagrams; annotations are included in print and export outputs.

---

## User Workflow

1. User connects and selects database.
2. User opens ERD page.
3. User chooses schema scope (All / subset / none) using existing schema control pattern.
4. User chooses tables (filtered by selected schema scope).
5. User clicks **Render Diagram**.
6. Diagram is shown with shape-aware default auto-layout and readable spacing.
7. User can:
   - switch layout mode,
   - manually move nodes,
   - save or reset layout,
   - print/export.

---

## UI/UX Plan

### 1) Pre-Render Selection Panel

Top-of-page panel (before rendering):

- **Schema Selection**
  - Reuse existing multi-select schema workflow pattern.
  - Include Apply action to refresh available tables.
  - Display breadcrumb-consistent scope summary.

- **Table Selection**
  - Multi-select table list filtered by schema scope.
  - Search box for table name.
  - Select All / Clear All for currently filtered list.
  - Selection summary (count + schema distribution).

- **Render Controls**
  - Render Diagram button (enabled when at least one table selected).
  - Include Suggested Relationships toggle.
  - Future option: Max Relationship Depth.

### 2) Diagram Surface

- SVG-based pan/zoom viewport.
- Theme-aware rendering that follows the selected app theme (dark/light/ocean), using accessible contrast tokens.
- Table nodes with:
  - table name,
  - schema label,
  - key markers (PK/FK),
  - optional column expand/collapse.
- Directional relationship connectors.
- Legend for symbols/line styles.
- User text annotations:
  - add annotation,
  - edit/delete annotation,
  - drag annotation placement,
  - optional anchor to node/edge/free-canvas.
- Optional "mile-high" mini-map overview (phase 2/3).

### 3) Spacing and Legibility Controls

User controls:
- Node spacing: Compact / Normal / Spacious
- Connector routing: Straight / Orthogonal (phase-dependent)
- Font size: Small / Medium / Large
- Fit-to-view and Reset-view actions

Guidelines:
- Prevent overlap by default.
- Preserve minimum clickable target sizes.
- Use adaptive spacing under high node density.

### 4) Auto vs Manual Arrangement

#### Auto Arrangement
- Default on first render.
- Layout strategy chosen automatically by graph shape:
  - Taller graphs: top-down hierarchy.
  - Wider graphs: left-to-right dependency flow.
- User can switch layout strategy after render.

#### Manual Arrangement
- Drag-and-drop node repositioning.
- Optional node lock.
- Re-run auto layout with lock preservation (phase 2+).
- Save/reload per-user layout (database + schema-scope aware).

---

## Printing and Export Plan

### Supported Output Types

1. **Print directly from browser** (primary PDF path via browser print-to-PDF)
2. **Export image**: PNG (phase 1), SVG (phase 2)
3. **Server-native PDF generation** is out of initial scope

### Standard Print Sizes

Support in portrait/landscape:
- A4
- A3
- Letter (8.5x11)
- Legal (8.5x14)
- Tabloid (11x17)

### Print/Export Options

- Page size selector
- Orientation selector
- Scale mode:
  - Fit to page
  - Fit width
  - 100% (actual)
- Include legend toggle
- Include metadata footer (server/database/schema scope/timestamp)
- Include annotation text and positions (always on for consistency)

### Print Readability and Pagination Rules

- On-screen diagram honors selected UI theme.
- Print defaults to high-contrast output (white background, dark text/lines) for legibility.
- Optionally preserve theme colors for exported image variants where readability remains compliant.
- Do not rely on color alone to convey meaning.
- Keep line weights and font sizes readable in print.
- Keep diagram objects intact across pages (no split boxes, circles, ellipses, labels, callouts, or annotation text blocks).
- Where needed, tile across multiple pages with overlap-safe connector handling.

---

## Accessibility (ADA/WCAG) Plan

1. Keyboard navigation for controls and key diagram actions.
2. Screen-reader labels for filters, render options, annotation controls, and export settings.
3. Color palettes that meet contrast requirements.
4. Non-color indicators (icons/text/line styles) for relationship types.
5. Visible focus indicators at all zoom levels.
6. Annotation text must meet minimum readable font sizing in both screen and print modes.

---

## Architecture Plan

### Front-End

- Enhance existing ERD page with:
  - Selection panel
  - SVG diagram viewport
  - Layout/spacing toolbar
  - Print/export panel

Implementation direction:
1. Razor page for workflow and controls
2. JavaScript diagram module for SVG render/layout interactions
3. Blazor integration only if needed in later phase

### Back-End

- Reuse existing discovery services for:
  - table metadata,
  - foreign key relationships,
  - schema scope filtering.
- Keep provider-specific SQL confined to provider implementations.
- Add ERD graph DTO/view model for normalized payload.

### Session and Persistence

- Reuse existing session values for connection/database/schema scope.
- Persist per-user layout settings and saved coordinates for selected scopes.
- Optional user defaults (future): preferred spacing, print size, orientation.

---

## Performance and Reliability Criteria

1. Fast feedback on render start (loading/progress indicators).
2. Large-diagram guardrails:
   - warning thresholds,
   - staged rendering,
   - cancellation support.
3. Explicit timeout and error handling messages.
4. Export validation:
   - non-empty artifact checks,
   - correct MIME/content signatures,
   - no success-shaped failure downloads.

---

## Phased Implementation Plan

### Phase 1 - Core ERD UI

- Schema + table pre-render selection UX
- SVG rendering with shape-aware default auto layout
- Zoom/pan + fit-to-view
- Spacing presets
- Browser print with size/orientation/scale controls
- PNG export
- Accessibility baseline for controls and rendered diagram

### Phase 2 - Enhanced Layout and Export

- Manual node movement + node lock
- Persist/reload per-user layouts
- Additional layout strategy switching
- Mile-high mini-map overview
- SVG export
- Multi-page print tiling rules (no split node boxes)

### Phase 3 - Advanced Diagram Intelligence

- Incremental/staged rendering for very large graphs
- Relationship path highlight/focus mode
- Constraint overlays where supported
- Saved named layout profiles

---

## Success Criteria

1. Users can select schema(s) and table(s) before rendering.
2. First render is legible by default.
3. Layout/spacing controls are predictable and useful.
4. Manual arrangement persists correctly per user and scope.
5. Print/export works on standard paper sizes with expected scaling.
6. Multi-page outputs keep table boxes intact.
7. Accessibility checks pass agreed baseline requirements.
8. Cross-provider behavior is consistent at workflow level.

---

## Risks and Mitigations

1. **Large schema complexity**
   - Mitigation: pre-render selection, warnings, staged rendering.

2. **Layout quality variance**
   - Mitigation: strategy switching, spacing presets, reset controls.

3. **Print scaling/pagination issues**
   - Mitigation: explicit print profiles, diagram-object-boundary pagination rules.

4. **Provider differences**
   - Mitigation: provider-native discovery + shared normalized graph model.

5. **User effort loss from unsaved manual work**
   - Mitigation: auto-save and explicit save/revert layout actions.

---

## Additional Implementation Notes

1. Prefer deterministic layout IDs so the same selection can reload the same saved arrangement.
2. Use stable node keys (provider/schema/table identity) to avoid coordinate drift when re-rendering.
3. Add telemetry around render size/timeouts to tune thresholds after initial release.
4. Keep export styles aligned with the selected UI theme only when readability is preserved; print defaults should prioritize contrast.
5. Reuse existing settings persistence infrastructure where possible for ERD defaults.
6. Centralize ERD theme tokens and treat them as a generic contract (`--dp-erd-*`) so any future theme can map ERD colors once while preserving line/box/text contrast rules.
7. Serialize annotation content/position/anchor data with saved layouts so print/export and reload remain consistent.

---

## Implementation Task List

### A. Planning-to-Backlog Breakdown

- [ ] Create ERD epic and phase-based stories (Phase 1/2/3)
- [ ] Define acceptance criteria per story using this plan
- [ ] Define non-functional requirements (performance/accessibility/export reliability)

### B. Data and View Model Work

- [ ] Define ERD graph DTOs (nodes, edges, metadata)
- [ ] Add mapping from discovery services to ERD DTOs
- [ ] Add schema/table filtering contracts for ERD payload generation

### C. UI Workflow and Page Model

- [ ] Add pre-render schema selection integration on ERD page
- [ ] Add table selector with search/select-all/clear-all
- [ ] Add render command flow and loading states
- [x] Add warning UX for large-diagram thresholds

### D. Diagram Rendering Layer

- [ ] Implement SVG rendering surface
- [ ] Implement theme-aware rendering (dark/light/ocean palettes via shared theme tokens)
- [ ] Implement zoom/pan/fit/reset controls
- [ ] Implement shape-aware default auto-layout selection
- [ ] Implement spacing presets and font-size modes
- [ ] Implement layout strategy switcher

### E. Manual Layout and Persistence

- [ ] Implement drag-drop node movement
- [ ] Implement node locking
- [ ] Implement annotation create/edit/delete and placement controls
- [ ] Implement per-user layout persistence keying (user+database+schema scope)
- [ ] Persist annotation content/position/anchor with layout state
- [ ] Implement save/reload/reset layout actions

### F. Print and Export

- [ ] Implement print panel (size, orientation, scale)
- [ ] Implement print stylesheet/profile for high-contrast output
- [ ] Ensure user annotations are included in all print/export outputs
- [x] Implement pagination rules to avoid splitting diagram objects (boxes, circles, ellipses, labels, callouts, annotations)
- [ ] Implement PNG export
- [ ] Implement SVG export (phase 2)

### G. Accessibility

- [ ] Add keyboard navigation and focus management
- [ ] Add ARIA labels and screen-reader text
- [ ] Validate non-color cues for relationship types
- [ ] Run contrast checks for on-screen and print output

### H. Performance and Reliability

- [ ] Add staged rendering pipeline for large diagrams
- [ ] Add cancel behavior and timeout handling
- [ ] Add artifact validation for exports
- [ ] Add instrumentation for render time and graph size

### I. Testing and Validation

- [ ] Unit tests for ERD DTO mapping and filter logic
- [ ] Unit tests for layout persistence keying and lifecycle
- [ ] UI/integration tests for selection -> render workflow
- [x] Export tests for size/orientation/scale outcomes
- [ ] Accessibility test checklist execution
- [ ] Cross-provider validation checklist

### J. Documentation and Rollout

- [ ] Update user docs for ERD workflow and print/export usage
- [ ] Add troubleshooting section for large diagrams and print scaling
- [ ] Add release notes entry for ERD visual UI

---

## Phase-Grouped Execution Backlog

This section groups the implementation checklist into executable delivery phases with clear entry/exit criteria.

### Phase 0 - Foundation and Contract Definition

**Goal:** Lock data contracts, acceptance criteria, and implementation boundaries before UI/rendering work.

**Scope:**
- [x] Create ERD epic and phase-based stories (Phase 1/2/3) - contract v1 below
- [x] Define acceptance criteria per story using this plan - contract v1 below
- [x] Define non-functional requirements (performance/accessibility/export reliability) - contract v1 below
- [x] Define ERD graph DTOs (nodes, edges, metadata) - contract v1 below
- [x] Add mapping from discovery services to ERD DTOs - contract v1 below
- [x] Add schema/table filtering contracts for ERD payload generation - contract v1 below

**Exit Criteria:**
- DTO contracts approved and stable
- Story acceptance criteria agreed
- NFR targets documented and testable

#### Phase 0 Deliverables (Contract v1 - Approval Ready)

##### Epic and Stories

- **Epic:** ERD Visual Diagram Experience
- **Story P1-1:** Schema/table selection and render command flow
- **Story P1-2:** SVG rendering surface with theme-aware styles
- **Story P1-3:** Print controls and PNG export baseline
- **Story P2-1:** Manual layout, locking, and per-user persistence
- **Story P2-2:** Annotation authoring and persistence
- **Story P2-3:** SVG export and pagination integrity rules
- **Story P3-1:** Staged rendering and large-graph resilience
- **Story P3-2:** Mile-high overview and focus/highlight interactions

##### Acceptance Criteria (Contract)

1. When users select schemas/tables and click Render, ERD displays only matching nodes/edges.
2. ERD styling follows the active app theme; dark theme uses dark background + high-contrast connectors/text.
3. Users can add/edit/delete text annotations; saved annotations reappear at the same positions.
4. Printed/exported outputs include annotations and preserve page-size/orientation/scale settings.
5. Multi-page outputs do not split diagram objects (including table boxes, circles, ellipses, labels, callouts, and annotation text blocks).
6. Layout reload is scoped by user + database + schema scope.
7. Failure states (render/export) are explicit and user-actionable.

##### Non-Functional Requirements (Contract)

- **Reliability:** Export/render actions fail with explicit error messages; no success-shaped downloads.
- **Performance:** Render action shows immediate feedback (< 300 ms to visible loading state).
- **Scalability:** Large-graph mode must warn before staged rendering and allow cancel.
- **Accessibility:** Keyboard-only operation for core controls, annotation actions, and export panel.
- **Visual consistency:** Theme token usage aligns with app theme system; print defaults prioritize legibility.

##### ERD DTO Contract (Contract)

```csharp
public sealed record ErdGraphDto(
    string Provider,
    string Database,
    string SchemaScopeKey,
    IReadOnlyList<ErdNodeDto> Nodes,
    IReadOnlyList<ErdEdgeDto> Edges,
    IReadOnlyList<ErdAnnotationDto> Annotations,
    ErdRenderMetadataDto Metadata);

public sealed record ErdNodeDto(
    string NodeKey,
    string Schema,
    string Table,
    double X,
    double Y,
    bool IsLocked,
    bool IsExpanded);

public sealed record ErdEdgeDto(
    string EdgeKey,
    string FromNodeKey,
    string ToNodeKey,
    string RelationshipType,
    string? Label);

public sealed record ErdAnnotationDto(
    string AnnotationKey,
    string Text,
    double X,
    double Y,
    string AnchorType,
    string? AnchorKey,
    string? StyleKey);

public sealed record ErdRenderMetadataDto(
    string Theme,
    string LayoutMode,
    string SpacingMode,
    DateTimeOffset GeneratedAtUtc,
    string Version);
```

##### Mapping and Filtering Contract (Contract)

1. Input filters: provider, database, schema scope token(s), selected table identity list.
2. Mapping source: existing discovery services for tables/relationships.
3. Mapping output: normalized node/edge identities using stable keys (`provider|schema|table`).
4. Annotation scope: stored/loaded by user + provider + database + schema scope + table selection hash.
5. Theme mapping: renderer consumes normalized theme token names, not hardcoded colors.
6. Export mapping: print/export pipeline consumes identical graph+annotation payload used on screen.

##### Phase 0 Definition of Done

- [x] Story map defined for Phases 1-3
- [x] Acceptance criteria contract documented
- [x] NFR contract documented with measurable checks
- [x] DTO contract drafted with annotation/theme support
- [x] Mapping/filtering contract documented
- [x] Product-owner sign-off on Phase 0 contract section

### Phase 1 - Core Renderable ERD (MVP)

**Status:** Complete

**Goal:** Deliver end-to-end usable ERD rendering with schema/table pre-selection and reliable print basics.

**Scope:**
- [x] Add pre-render schema selection integration on ERD page
- [x] Add table selector with search/select-all/clear-all
- [x] Add render command flow and loading states
- [x] Implement SVG rendering surface
- [x] Implement theme-aware rendering (active theme, including dark defaults)
- [x] Implement zoom/pan/fit/reset controls
- [x] Implement shape-aware default auto-layout selection
- [x] Implement spacing presets and font-size modes
- [x] Implement print panel (size, orientation, scale)
- [x] Implement print stylesheet/profile for high-contrast output
- [x] Implement PNG export
- [x] Add keyboard navigation and focus management
- [x] Add ARIA labels and screen-reader text
- [x] Validate non-color cues for relationship types
- [x] Run contrast checks for on-screen and print output
- [x] Unit tests for ERD DTO mapping and filter logic
- [x] UI/integration tests for selection -> render workflow

**Exit Criteria:**
- User can select schemas/tables and render ERD
- First-render layout and spacing are legible
- ERD visual styling follows the active app theme
- Print works on supported sizes with scaling controls
- Accessibility baseline passes agreed checklist

### Phase 2 - Layout Persistence and Advanced Output

**Goal:** Add manual arrangement persistence and stronger print/export behavior.

**Scope:**
- [x] Implement drag-drop node movement
- [x] Implement node locking
- [x] Implement annotation create/edit/delete and placement controls
- [x] Implement per-user layout persistence keying (user+database+schema scope)
- [x] Persist annotation content/position/anchor with layout state
- [x] Implement save/reload/reset layout actions
- [x] Implement layout strategy switcher
- [x] Implement SVG export
- [x] Ensure user annotations are included in print/export outputs
- [x] Implement pagination rules to avoid splitting diagram objects (boxes, circles, ellipses, labels, callouts, annotations)
- [x] Add warning UX for large-diagram thresholds
- [x] Unit tests for layout persistence keying and lifecycle
- [x] Export tests for size/orientation/scale outcomes

**Exit Criteria:**
- Manual layout can be saved and reliably restored
- Multi-page print/export keeps diagram objects intact (no split boxes, circles, ellipses, labels, callouts, or annotation text blocks)
- Users can switch layout strategies predictably

### Phase 3 - Scale, Staging, and Intelligence

**Goal:** Make large diagrams resilient and easier to navigate.

**Scope:**
- [ ] Add staged rendering pipeline for large diagrams
- [ ] Add cancel behavior and timeout handling
- [ ] Add instrumentation for render time and graph size
- [ ] Implement mile-high mini-map overview
- [ ] Relationship path highlight/focus mode
- [ ] Constraint overlays where supported
- [ ] Add artifact validation for exports
- [ ] Cross-provider validation checklist
- [ ] Accessibility test checklist execution (full pass)

**Exit Criteria:**
- Large diagrams render with warning + staged behavior
- Timeouts/cancel paths are explicit and reliable
- Telemetry supports threshold tuning

### Phase 4 - Hardening and Rollout

**Goal:** Final validation, docs completion, and production readiness.

**Scope:**
- [ ] Update user docs for ERD workflow and print/export usage
- [ ] Add troubleshooting section for large diagrams and print scaling
- [ ] Add release notes entry for ERD visual UI
- [ ] Run full cross-provider regression for ERD workflow

**Exit Criteria:**
- Documentation complete for end users
- Provider regression checklist passes
- Feature is rollout-ready

---

## Summary

This plan now includes the agreed baseline decisions, a detailed implementation checklist, and an execution sequence grouped into practical delivery phases. It prioritizes usability, accessibility, provider consistency, and reliable export behavior while scaling in controlled increments for larger datasets.
