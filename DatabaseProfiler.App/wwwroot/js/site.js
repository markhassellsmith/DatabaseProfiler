// Please see documentation at https://learn.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.

// Write your JavaScript code.

(() => {
  const showSchemaPanel = (hash) => {
    if (!hash || !hash.startsWith('#schema-')) {
      return;
    }

    const panel = document.querySelector(hash);
    if (!(panel instanceof HTMLElement) || !panel.classList.contains('schema-browser-panel')) {
      return;
    }

    const collapse = panel.querySelector('.accordion-collapse');
    if (!(collapse instanceof HTMLElement)) {
      return;
    }

    const instance = bootstrap.Collapse.getOrCreateInstance(collapse, { toggle: false });
    const scrollToPanel = () => panel.scrollIntoView({ behavior: 'smooth', block: 'start' });

    if (collapse.classList.contains('show')) {
      scrollToPanel();
      return;
    }

    collapse.addEventListener('shown.bs.collapse', scrollToPanel, { once: true });
    instance.show();
  };

  const initializeSchemaSelections = () => {
    document.querySelectorAll('[data-schema-selection]').forEach((selection) => {
      if (!(selection instanceof HTMLElement)) {
        return;
      }

      const checkboxes = Array.from(selection.querySelectorAll('[data-schema-checkbox]'))
        .filter((checkbox) => checkbox instanceof HTMLInputElement);
      const applyButton = selection.querySelector('[data-schema-apply]');
      const emptyMessage = selection.querySelector('[data-schema-empty-message]');
      const status = selection.querySelector('[data-schema-selection-status]');
      const collapseToggle = selection.querySelector('[data-schema-collapse-toggle]');
      const collapseIcon = selection.querySelector('[data-schema-collapse-icon]');
      const collapseLabel = selection.querySelector('[data-schema-collapse-label]');
      const collapsibleParts = Array.from(selection.querySelectorAll('[data-schema-selection-content]'))
        .filter((part) => part instanceof HTMLElement);
      const allowEmpty = selection.dataset.schemaAllowEmpty === 'true';
      const forceExpanded = selection.dataset.schemaForceExpanded === 'true';
      const collapseKey = `dp.erd.schemaCollapsed:${selection.dataset.schemaCollapseKey || selection.id}`;
      let collapsed = false;
      try {
        collapsed = forceExpanded ? false : window.sessionStorage.getItem(collapseKey) === 'true';
      } catch {
        collapsed = false;
      }

      const syncCollapsedState = () => {
        collapsibleParts.forEach((part) => {
          part.classList.toggle('d-none', collapsed);
        });

        if (collapseToggle instanceof HTMLButtonElement) {
          collapseToggle.setAttribute('aria-expanded', collapsed ? 'false' : 'true');
        }

        if (collapseIcon instanceof HTMLElement) {
          collapseIcon.textContent = collapsed ? '▾' : '▴';
        }

        if (collapseLabel instanceof HTMLElement) {
          collapseLabel.textContent = collapsed ? 'Expand' : 'Collapse';
        }

        try {
          window.sessionStorage.setItem(collapseKey, collapsed ? 'true' : 'false');
        } catch {
        }
      };

      const updateSelectionState = () => {
        const selectedCount = checkboxes.filter((checkbox) => checkbox.checked).length;
        const selectionIsValid = allowEmpty || selectedCount > 0;

        if (status instanceof HTMLElement) {
          status.textContent = `${selectedCount} of ${checkboxes.length} selected`;
        }

        if (applyButton instanceof HTMLButtonElement) {
          applyButton.disabled = !selectionIsValid;
        }

        if (emptyMessage instanceof HTMLElement) {
          emptyMessage.hidden = selectionIsValid;
        }
      };

      selection.querySelectorAll('[data-schema-select-all]').forEach((button) => {
        button.addEventListener('click', () => {
          checkboxes.forEach((checkbox) => {
            checkbox.checked = true;
          });
          updateSelectionState();
        });
      });

      selection.querySelectorAll('[data-schema-clear-all]').forEach((button) => {
        button.addEventListener('click', () => {
          checkboxes.forEach((checkbox) => {
            checkbox.checked = false;
          });
          updateSelectionState();
        });
      });

      checkboxes.forEach((checkbox) => checkbox.addEventListener('change', updateSelectionState));

      if (collapseToggle instanceof HTMLButtonElement) {
        collapseToggle.addEventListener('click', () => {
          collapsed = !collapsed;
          syncCollapsedState();
        });
      }

      if (applyButton instanceof HTMLButtonElement) {
        applyButton.addEventListener('click', () => {
          if (applyButton.disabled) {
            return;
          }

          collapsed = true;
          syncCollapsedState();
        });
      }

      syncCollapsedState();
      updateSelectionState();
    });
  };

  const initializeErdSelectionCollapse = () => {
    document.querySelectorAll('[data-erd-selection-toggle]').forEach((toggle) => {
      if (!(toggle instanceof HTMLButtonElement)) {
        return;
      }

      const tableCard = toggle.closest('[data-erd-table-selection-card]');
      if (!(tableCard instanceof HTMLElement)) {
        return;
      }

      const collapsibleParts = Array.from(tableCard.querySelectorAll('[data-erd-table-selection-content]'))
        .filter((part) => part instanceof HTMLElement);
      const icon = toggle.querySelector('[data-erd-selection-toggle-icon]');
      const label = toggle.querySelector('[data-erd-selection-toggle-label]');
      const collapseKey = 'dp.erd.tableSelectionCollapsed';
      let collapsed = false;
      try {
        collapsed = window.sessionStorage.getItem(collapseKey) === 'true';
      } catch {
        collapsed = false;
      }

      const syncState = () => {
        collapsibleParts.forEach((part) => {
          part.classList.toggle('d-none', collapsed);
        });

        toggle.setAttribute('aria-expanded', collapsed ? 'false' : 'true');
        if (icon instanceof HTMLElement) {
          icon.textContent = collapsed ? '▾' : '▴';
        }

        if (label instanceof HTMLElement) {
          label.textContent = collapsed ? 'Expand' : 'Collapse';
        }

        try {
          window.sessionStorage.setItem(collapseKey, collapsed ? 'true' : 'false');
        } catch {
        }
      };

      toggle.addEventListener('click', () => {
        collapsed = !collapsed;
        syncState();
      });

      tableCard.querySelectorAll('#apply-table-selection, [data-apply-table-selection]').forEach((applyButton) => {
        if (!(applyButton instanceof HTMLButtonElement)) {
          return;
        }

        applyButton.addEventListener('click', () => {
          collapsed = true;
          syncState();
        });
      });

      syncState();
    });
  };

  const initializeErdScriptTableSelection = () => {
    if (document.getElementById('erd-diagram-payload')) {
      return;
    }

    const tableBody = document.getElementById('erd-table-body');
    if (!(tableBody instanceof HTMLElement)) {
      return;
    }

    const tableSearch = document.getElementById('table-search');
    const selectAll = document.getElementById('select-all-tables');
    const checkAll = document.getElementById('check-all-tables');
    const uncheckAll = document.getElementById('uncheck-all-tables');
    const selectedSummary = document.getElementById('selected-table-summary');
    const exportButton = document.getElementById('erd-export-button');

    const tableRows = () => Array.from(tableBody.querySelectorAll('tr'));
    const checkboxes = () => tableRows()
      .flatMap((row) => Array.from(row.querySelectorAll('.table-checkbox')))
      .filter((checkbox) => checkbox instanceof HTMLInputElement);
    const visibleRows = () => tableRows().filter((row) => row.style.display !== 'none');
    const visibleCheckboxes = () => visibleRows()
      .flatMap((row) => Array.from(row.querySelectorAll('.table-checkbox')))
      .filter((checkbox) => checkbox instanceof HTMLInputElement);

    const syncSelectionSummary = () => {
      const selectedCount = checkboxes().filter((checkbox) => checkbox.checked).length;
      const visibleCount = visibleCheckboxes().length;
      const totalCount = checkboxes().length;

      if (selectedSummary instanceof HTMLElement) {
        selectedSummary.textContent = `${selectedCount} selected (${visibleCount} visible / ${totalCount} total)`;
      }

      if (exportButton instanceof HTMLButtonElement) {
        exportButton.disabled = selectedCount === 0;
      }

      if (selectAll instanceof HTMLInputElement) {
        if (visibleCount === 0) {
          selectAll.checked = false;
          selectAll.indeterminate = false;
        } else {
          const checkedVisible = visibleCheckboxes().filter((checkbox) => checkbox.checked).length;
          selectAll.checked = checkedVisible === visibleCount;
          selectAll.indeterminate = checkedVisible > 0 && checkedVisible < visibleCount;
        }
      }
    };

    const applySearchFilter = () => {
      const term = (tableSearch instanceof HTMLInputElement ? tableSearch.value : '').trim().toLowerCase();
      tableRows().forEach((row) => {
        const value = row.getAttribute('data-table-search') || '';
        row.style.display = value.includes(term) ? '' : 'none';
      });

      syncSelectionSummary();
    };

    const setFilteredSelection = (checked) => {
      visibleCheckboxes().forEach((checkbox) => {
        checkbox.checked = checked;
      });

      syncSelectionSummary();
    };

    checkboxes().forEach((checkbox) => checkbox.addEventListener('change', syncSelectionSummary));

    if (tableSearch instanceof HTMLInputElement) {
      tableSearch.addEventListener('input', applySearchFilter);
    }

    if (selectAll instanceof HTMLInputElement) {
      selectAll.addEventListener('change', () => setFilteredSelection(selectAll.checked));
    }

    if (checkAll instanceof HTMLButtonElement) {
      checkAll.addEventListener('click', () => setFilteredSelection(true));
    }

    if (uncheckAll instanceof HTMLButtonElement) {
      uncheckAll.addEventListener('click', () => setFilteredSelection(false));
    }

    applySearchFilter();
    syncSelectionSummary();
  };

  document.addEventListener('DOMContentLoaded', () => {
    const syncProfilingTableScrollbars = () => {
      const topScrollbar = document.querySelector('.profiling-table-scrollbar');
      const tableContainer = document.querySelector('.profiling-page .table-responsive');

      if (!(topScrollbar instanceof HTMLElement) || !(tableContainer instanceof HTMLElement)) {
        return;
      }

      const syncFromTop = () => {
        tableContainer.scrollLeft = topScrollbar.scrollLeft;
      };

      const syncFromTable = () => {
        topScrollbar.scrollLeft = tableContainer.scrollLeft;
      };

      topScrollbar.addEventListener('scroll', syncFromTop);
      tableContainer.addEventListener('scroll', syncFromTable);

      syncFromTable();
    };

    document.querySelectorAll('a[data-schema-panel-link]').forEach((link) => {
      link.addEventListener('click', (event) => {
        event.preventDefault();

        const href = link.getAttribute('href');
        if (!href) {
          return;
        }

        if (window.location.hash === href) {
          showSchemaPanel(href);
          return;
        }

        window.location.hash = href;
      });
    });

    document.querySelectorAll('[data-bs-toggle="tooltip"]').forEach((element) => {
      if (element instanceof HTMLElement) {
        bootstrap.Tooltip.getOrCreateInstance(element);
      }
    });

    initializeSchemaSelections();
    initializeErdSelectionCollapse();
    initializeErdScriptTableSelection();
    showSchemaPanel(window.location.hash);
    syncProfilingTableScrollbars();
  });

  window.addEventListener('hashchange', () => {
    showSchemaPanel(window.location.hash);
  });
})();
