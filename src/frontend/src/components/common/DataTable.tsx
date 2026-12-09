import {
  type ColumnDef, type RowData, createSortedRowModel, rowSortingFeature, sortFn_alphanumeric, sortFn_basic, sortFn_datetime,
  tableFeatures, useTable,
} from '@tanstack/react-table'
import { RiArrowDownSLine, RiArrowUpSLine } from '@remixicon/react'

/** Features used by the Hub tables (TanStack Table v9, D-060): sorting only, for now. */
export const hubTableFeatures = tableFeatures({
  rowSortingFeature,
  sortedRowModel: createSortedRowModel(),
  sortFns: { alphanumeric: sortFn_alphanumeric, datetime: sortFn_datetime, basic: sortFn_basic },
})

export type HubColumn<T extends RowData> = ColumnDef<typeof hubTableFeatures, T, any>

/** Table in the wireframe style: sortable headers, empty state. */
export function DataTable<T extends RowData>({ data, columns, empty, label }: { data: T[]; columns: HubColumn<T>[]; empty: string; label: string }) {
  const table = useTable({ features: hubTableFeatures, columns, data })

  return (
    <div className="overflow-x-auto">
      <table className="w-full border-collapse" aria-label={label}>
        <thead>
          {table.getHeaderGroups().map((group) => (
            <tr key={group.id}>
              {group.headers.map((header) => {
                const sorted = header.column.getIsSorted()
                return (
                  <th key={header.id} scope="col"
                    aria-sort={sorted === 'asc' ? 'ascending' : sorted === 'desc' ? 'descending' : undefined}
                    className="border-b px-5 py-3 text-left text-[12px] font-medium tracking-[.08em] whitespace-nowrap text-[#8496ab] uppercase">
                    {header.column.getCanSort() ? (
                      <button type="button" onClick={header.column.getToggleSortingHandler()}
                        className="inline-flex items-center gap-1 rounded tracking-[.08em] uppercase hover:text-title">
                        <table.FlexRender header={header} />
                        {sorted === 'asc' && <RiArrowUpSLine className="size-3.5" aria-hidden />}
                        {sorted === 'desc' && <RiArrowDownSLine className="size-3.5" aria-hidden />}
                      </button>
                    ) : <table.FlexRender header={header} />}
                  </th>
                )
              })}
            </tr>
          ))}
        </thead>
        <tbody>
          {table.getRowModel().rows.map((row) => (
            <tr key={row.id} className="hover:bg-[#f5f9ff]">
              {row.getAllCells().map((cell) => (
                <td key={cell.id} className="h-[62px] px-5 align-middle text-[15px] text-title">
                  <table.FlexRender cell={cell} />
                </td>
              ))}
            </tr>
          ))}
          {data.length === 0 && (
            <tr><td colSpan={columns.length} className="px-5 py-10 text-center text-sm text-muted-foreground">{empty}</td></tr>
          )}
        </tbody>
      </table>
    </div>
  )
}
