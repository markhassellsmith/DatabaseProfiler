# Constraints Feature Documentation

This directory contains comprehensive documentation for the DatabaseProfiler Constraints browser feature, which enables discovery, browsing, and export of database constraints across all supported database providers.

## Overview

The Constraints feature provides users with:
- **Discovery** - Automatic discovery of all constraint types (PK, FK, UNIQUE, CHECK, NOT NULL)
- **Browsing** - Searchable, filterable constraint browser UI at `/Constraints`
- **Reporting** - Excel export of discovered constraints
- **Provider Support** - Full support for Oracle, SQL Server, PostgreSQL, MySQL, Db2, and MicrosoftAccess

## Feature Guide

The Constraints browser is available at `/Constraints` and follows the same navigation and schema-selection workflow as Relationships. It provides a searchable, provider-aware view of constraint metadata and exports constraint reports through the Reports menu.

Implementation notes:
- Provider discovery is implemented behind `IDatabaseMetadataProvider.DiscoverConstraintsAsync()`.
- Constraint data is aggregated in `ConstraintBrowserViewModel` for the Razor page.
- Primary and foreign keys remain available in relationship-oriented features; Constraints is the broader constraint audit view.

## Implementation Status

### ✅ Completed (Phase 1 & 2)
- [x] Constraint discovery for all 6 database providers
- [x] Constraint models and view models
- [x] `/Constraints` browser page with UI
- [x] Search and filtering functionality
- [x] Excel export (ConstraintReportService)
- [x] Integration with Reports menu
- [x] Navigation link in main navbar
- [x] Full test coverage (86 tests passing)

### 📋 Planned (Phase 3+)
- [ ] ERD enhancement with constraint indicators
- [ ] Constraints tab in Schema Object Browser
- [ ] NOT NULL constraints in Column Browser
- [ ] Constraint analysis and health reporting
- [ ] Constraint validation tools

## Architecture Overview

```
User Interface (Razor Pages)
  └─ /Constraints/Index.cshtml
	  └─ /Constraints/Index.cshtml.cs (Page Model)
		  └─ SchemaDiscoveryService.DiscoverConstraintsAsync()
			  └─ IDatabaseMetadataProvider.DiscoverConstraintsAsync()
				  ├─ OracleMetadataProvider.DiscoverConstraintsAsync()
				  ├─ SqlServerMetadataProvider.DiscoverConstraintsAsync()
				  ├─ PostgreSqlMetadataProvider.DiscoverConstraintsAsync()
				  ├─ MySqlMetadataProvider.DiscoverConstraintsAsync()
				  ├─ Db2MetadataProvider.DiscoverConstraintsAsync()
				  └─ MicrosoftAccessMetadataProvider.DiscoverConstraintsAsync()

Reporting (Excel Export)
  └─ ConstraintReportService.GenerateExcelReport()
	  └─ /Constraints/Index.cshtml.cs (OnPostExportAsync)

Models
  ├─ ConstraintModel.cs
  ├─ ConstraintBrowserViewModel.cs
  └─ ConstraintType enum (5 types)
```

## Constraint Types Supported

| Type | Description | Multi-Column | Provider Coverage |
|------|-------------|--------------|-------------------|
| PRIMARY KEY | Table primary key | ✓ | All 6 |
| FOREIGN KEY | Referential integrity | ✓ | All 6 |
| UNIQUE | Uniqueness constraint | ✓ | All 6 |
| CHECK | Conditional constraint | ✓ | All 6 |
| NOT NULL | Null prohibition | ✗ | All 6 |

## Key Design Decisions

### 1. Separate Feature from Relationships
**Decision**: Create independent Constraints browser instead of extending Relationships

**Rationale**:
- Constraints are broader (5 types vs FK-only)
- Different metadata requirements
- Different UI needs (audit view vs discovery view)
- Independent evolution path

### 2. Static Discovery Services
**Decision**: Use static `*ConstraintDiscovery` classes (e.g., `OracleConstraintDiscovery`)

**Rationale**:
- Consistent with existing `OracleRelationshipDiscovery` pattern
- Clean separation between logic and provider
- Easier unit testing
- Reusable across contexts

### 3. UI Page Pattern
**Decision**: Mirror `/Relationships` page structure for `/Constraints`

**Rationale**:
- User familiarity with consistent pattern
- Reuses proven UI components and patterns
- Maintainability through consistency
- Clear mental model for users

### 4. Provider Feature Flag
**Decision**: Add `DatabaseFeature.Constraints` capability check

**Rationale**:
- Graceful degradation for providers with limited support
- Clear messaging in UI when unavailable
- Extensible for future provider additions
- Separates capability detection from discovery logic

## Provider-Specific Notes

### Oracle
- **Strength**: Complete metadata including check conditions
- **Limitation**: `search_condition` column is LONG datatype (not CAST-able)
  - Workaround: Accept that CHECK conditions may not be fully queryable

### SQL Server
- **Strength**: Comprehensive constraint metadata
- **Limitation**: GROUP BY requires all non-aggregated columns
- **Implementation**: Uses STRING_AGG with proper grouping

### PostgreSQL
- **Strength**: Standards-compliant constraint discovery
- **Limitation**: FK delete rule detection uses default "CASCADE"
- **Implementation**: Can be enhanced for specific rule detection

### MySQL
- **Strength**: Full constraint support in 8.0.16+
- **Limitation**: CHECK_CONSTRAINTS view may not exist in older versions
- **Implementation**: Version-aware constraint detection

### Db2
- **Strength**: Comprehensive catalog system
- **Limitation**: Limited public documentation for some metadata views
- **Implementation**: Follows standard SQL catalog patterns

### MicrosoftAccess
- **Strength**: Works with available schema
- **Limitation**: Only PK, FK, and UNIQUE constraints supported
- **Implementation**: Best-effort discovery from limited system tables

## Testing

All implementations include comprehensive test coverage:
- Unit tests for each constraint type discovery
- Tests for model aggregation and display logic
- Tests for display properties and formatting
- Edge case handling (null values, missing schemas, etc.)
- Full test suite: **86/86 passing** ✅

## Usage Examples

### Display Constraints
```
User navigates to /Constraints → SchemaDiscoveryService discovers constraints
→ ConstraintBrowserViewModel aggregates results → Razor view displays 5 tables
→ User can search, filter, and analyze
```

### Export to Excel
```
User clicks "Export to Excel" → OnPostExportAsync handler → ConstraintReportService
→ Generates workbook with separate sheets per constraint type → Downloads file
```

## Future Enhancement Opportunities

### Short Term
1. **ERD Enhancement** - Overlay constraint indicators on entity diagrams
2. **Schema Browser Integration** - Add Constraints tab to object browser
3. **Column Browser** - Show NOT NULL constraints with column details

### Medium Term
1. **Analysis Reports** - Constraint coverage, health, disabled alerts
2. **Validation Tools** - Check data compliance with constraints
3. **Change Tracking** - Monitor constraint changes over time

### Long Term
1. **Performance Tuning** - Correlate constraints with index recommendations
2. **Migration Planning** - Impact analysis for constraint-related migrations
3. **Advanced Filtering** - Query builder for complex constraint searches

## References

- **Main DatabaseProfiler Documentation**: See root `README.md`
- **Related Features**: Relationships browser, ERD generation
- **Test Files**: `DatabaseProfiler.Tests/*ConstraintDiscoveryTests.cs`
- **Source Files**: `DatabaseProfiler.App/Services/Discovery/Providers/*ConstraintDiscovery.cs`

## References

- Main application documentation: [root README](../../../../README.md)
- Constraint source: `DatabaseProfiler.App/Services/Discovery/Providers/*ConstraintDiscovery.cs`
- Constraint page: `DatabaseProfiler.App/Pages/Constraints/Index.cshtml`
- Constraint tests: `DatabaseProfiler.Tests/*Constraint*Tests.cs`

---

**Last Updated**: 2026-12-12
