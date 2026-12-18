export type Span = { start: number; end: number };

/** Gives each span a row so that no two spans in the same row overlap. Spans that merely touch share a row. */
export function packRows<T extends Span>(items: T[]): { item: T; row: number }[] {
  const rowEnds: number[] = [];
  return [...items]
    .sort((a, b) => a.start - b.start || a.end - b.end)
    .map((item) => {
      let row = rowEnds.findIndex((end) => end <= item.start);
      if (row === -1) row = rowEnds.length;
      rowEnds[row] = item.end;
      return { item, row };
    });
}
