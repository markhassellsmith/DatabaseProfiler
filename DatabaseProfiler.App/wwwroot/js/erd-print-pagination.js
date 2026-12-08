((root) => {
  const pageSizeByName = {
    A4: { width: 8.27, height: 11.69 },
    A3: { width: 11.69, height: 16.54 },
    Letter: { width: 8.5, height: 11 },
    Legal: { width: 8.5, height: 14 },
    Tabloid: { width: 11, height: 17 }
  };

  const clampScale = (candidate) => {
    const parsed = Number(candidate);
    if (!Number.isFinite(parsed)) {
      return 1;
    }

    return Math.max(0.5, Math.min(1, parsed));
  };

  const getPrintPageMetrics = (size, orientation, scale) => {
    const selectedSize = pageSizeByName[size] || pageSizeByName.A4;
    let widthInches = selectedSize.width;
    let heightInches = selectedSize.height;

    if (orientation === 'landscape') {
      const swap = widthInches;
      widthInches = heightInches;
      heightInches = swap;
    }

    const marginInches = 0.8;
    return {
      usableWidthPx: Math.max(96, (widthInches - marginInches) * 96),
      usableHeightPx: Math.max(96, (heightInches - marginInches) * 96),
      scale: clampScale(scale)
    };
  };

  const isBreakBlocked = (position, intervals) => intervals.some((item) => position > item.top && position < item.bottom);

  const findSafeBreak = (target, minBreak, maxForward, intervals) => {
    const step = 4;
    for (let y = target; y >= minBreak; y -= step) {
      if (!isBreakBlocked(y, intervals)) {
        return y;
      }
    }

    for (let y = target + step; y <= maxForward; y += step) {
      if (!isBreakBlocked(y, intervals)) {
        return y;
      }
    }

    return target;
  };

  const planSlices = (diagramWidth, diagramHeight, objectBounds, metrics) => {
    if (!(Number(diagramWidth) > 0) || !(Number(diagramHeight) > 0)) {
      return [];
    }

    const safeMetrics = metrics && Number(metrics.usableWidthPx) > 0 && Number(metrics.usableHeightPx) > 0
      ? {
          usableWidthPx: Number(metrics.usableWidthPx),
          usableHeightPx: Number(metrics.usableHeightPx),
          scale: clampScale(metrics.scale)
        }
      : getPrintPageMetrics('A4', 'landscape', 1);

    const unitsPerPage = (safeMetrics.usableHeightPx * Number(diagramWidth)) / (safeMetrics.usableWidthPx * safeMetrics.scale);
    if (!(unitsPerPage > 0)) {
      return [];
    }

    const intervals = Array.isArray(objectBounds)
      ? objectBounds
          .map((item) => ({
            top: Math.max(0, Number(item.top) || 0),
            bottom: Math.min(Number(diagramHeight), Number(item.bottom) || 0)
          }))
          .filter((item) => item.bottom > item.top)
          .sort((left, right) => left.top - right.top)
      : [];

    const slices = [];
    let start = 0;
    let safetyCounter = 0;

    while (start < Number(diagramHeight) - 1 && safetyCounter < 1000) {
      safetyCounter += 1;
      const naturalEnd = Math.min(Number(diagramHeight), start + unitsPerPage);
      if (naturalEnd >= Number(diagramHeight) - 1) {
        slices.push({ start, end: Number(diagramHeight) });
        break;
      }

      const minBreak = Math.min(naturalEnd, start + Math.max(96, unitsPerPage * 0.35));
      const maxForward = Math.min(Number(diagramHeight) - 1, start + unitsPerPage * 1.35);
      let safeEnd = findSafeBreak(naturalEnd, minBreak, maxForward, intervals);

      if (!(safeEnd > start)) {
        safeEnd = naturalEnd;
      }

      slices.push({ start, end: safeEnd });
      start = safeEnd;
    }

    return slices;
  };

  root.dpErdPrintPagination = {
    getPrintPageMetrics,
    planSlices
  };
})(typeof window !== 'undefined' ? window : globalThis);
