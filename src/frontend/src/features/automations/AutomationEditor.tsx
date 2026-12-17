import { useCallback, useEffect, useMemo, useState } from 'react'
import {
  Background, Controls, Handle, MarkerType, Position, ReactFlow, useEdgesState, useNodesState,
  type Connection, type Edge, type Node, type NodeProps,
} from '@xyflow/react'
import '@xyflow/react/dist/style.css'
import { RiAddLine, RiDeleteBinLine, RiErrorWarningLine } from '@remixicon/react'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { textareaClass } from '@/features/tasks/NewTaskDialog'
import {
  type BlockField, type BlockType, type Catalog, type ConfigValue, type Graph, type GraphNode, type GraphProblem,
  blockLabels, definitionOf, definitionsOf, kindKey, optionsOf, portsOf,
} from './api'
import { selectClass } from './styles'

type BlockData = { block: GraphNode; title: string; problems: string[] }
type BlockNode = Node<BlockData, 'block'>

const tones: Record<BlockType, string> = {
  Start: 'border-[#2f6fde]', Condition: 'border-[#d79a10]', Wait: 'border-[#8a63d2]', Action: 'border-[#1f9d6b]', End: 'border-[#8496ab]',
}


function titleOf(catalog: Catalog | undefined, block: GraphNode) {
  if (block.type === 'End') return 'Fine'
  const def = definitionOf(catalog, block)
  return def ? def.label : 'Scegli cosa fa'
}

function BlockCard({ data, selected }: NodeProps<BlockNode>) {
  const { block, title, problems } = data
  const ports = portsOf(block)
  return (
    <div className={`w-56 rounded-[12px] border border-l-4 bg-[#f0f7ff] px-3 py-2 text-left shadow-sm ${tones[block.type]} ${selected ? 'ring-2 ring-ring' : ''}`}>
      {block.type !== 'Start' && <Handle type="target" position={Position.Top} className="!size-2.5 !bg-[#8496ab]" />}
      <div className="flex items-center justify-between gap-2 text-[11px] font-medium tracking-[.06em] text-muted-foreground uppercase">
        {blockLabels[block.type]}
        {problems.length > 0 && <span title={problems.join('\n')} className="inline-flex items-center gap-0.5 text-danger-foreground">
          <RiErrorWarningLine className="size-3.5" aria-hidden />{problems.length}
        </span>}
      </div>
      <div className="mt-0.5 text-[14px] leading-[19px] font-medium text-foreground">{title}</div>
      {ports.length > 1 && <div className="mt-2 flex justify-between text-[11px] leading-4 text-muted-foreground">{ports.map((p) => <span key={p.port}>{p.label}</span>)}</div>}
      {ports.map((p, i) => (
        <Handle key={p.port} id={p.port} type="source" position={Position.Bottom} className="!size-2.5 !bg-[#2f6fde]"
          style={{ left: ports.length === 1 ? '50%' : `${((i + 1) * 100) / (ports.length + 1)}%` }} />
      ))}
    </div>
  )
}

const nodeTypes = { block: BlockCard }

function toFlow(graph: Graph, catalog: Catalog | undefined, problems: GraphProblem[]): { nodes: BlockNode[]; edges: Edge[] } {
  const nodes = graph.nodes.map((n): BlockNode => ({
    id: n.id, type: 'block', position: { x: n.x, y: n.y }, deletable: n.type !== 'Start',
    data: { block: n, title: titleOf(catalog, n), problems: problems.filter((p) => p.nodeId === n.id).map((p) => p.message) },
  }))
  const edges = graph.edges.map((e) => edgeOf(e.from, e.to, e.port, graph.nodes.find((n) => n.id === e.from)))
  return { nodes, edges }
}

function edgeOf(from: string, to: string, port: string, source?: GraphNode): Edge {
  const label = source ? portsOf(source).find((p) => p.port === port)?.label : undefined
  return {
    id: `${from}:${port}`, source: from, target: to, sourceHandle: port, label: label || undefined, type: 'smoothstep',
    markerEnd: { type: MarkerType.ArrowClosed }, labelStyle: { fontSize: 11 },
  }
}

function toGraph(nodes: BlockNode[], edges: Edge[]): Graph {
  return {
    nodes: nodes.map((n) => ({ ...n.data.block, x: Math.round(n.position.x), y: Math.round(n.position.y) })),
    edges: edges.map((e) => ({ from: e.source, to: e.target, port: e.sourceHandle ?? 'next' })),
  }
}

/**
 * The drawing of an automation (REQ-AUT-001, D-070): blocks on a canvas joined by arrows, one arrow per exit. The settings of the selected
 * block are on the right; the lists of values come from the catalog, so only what exists can be chosen.
 */
export function AutomationEditor({ graph, problems, catalog, readOnly, saving, onSave, onDirtyChange }: {
  graph: Graph; problems: GraphProblem[]; catalog: Catalog | undefined; readOnly: boolean; saving: boolean
  onSave: (graph: Graph) => void; onDirtyChange: (dirty: boolean) => void
}) {
  const initial = useMemo(() => toFlow(graph, catalog, problems), [graph, catalog, problems])
  const [nodes, setNodes, onNodesChange] = useNodesState<BlockNode>(initial.nodes)
  const [edges, setEdges, onEdgesChange] = useEdgesState<Edge>(initial.edges)
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [dirty, setDirtyState] = useState(false)
  const setDirty = useCallback((d: boolean) => { setDirtyState(d); onDirtyChange(d) }, [onDirtyChange])
  const selected = nodes.find((n) => n.id === selectedId)?.data.block
  // A new drawing (after a save, or a change made elsewhere) starts with nothing to save.
  useEffect(() => onDirtyChange(false), [onDirtyChange])

  const onConnect = useCallback((c: Connection) => {
    if (!c.source || !c.target || c.source === c.target) return
    const port = c.sourceHandle ?? 'next'
    const source = nodes.find((n) => n.id === c.source)?.data.block
    setEdges((all) => [...all.filter((e) => !(e.source === c.source && (e.sourceHandle ?? 'next') === port)), edgeOf(c.source!, c.target!, port, source)])
    setDirty(true)
  }, [nodes, setEdges, setDirty])

  const updateBlock = (id: string, change: (b: GraphNode) => GraphNode) => {
    setNodes((all) => all.map((n) => {
      if (n.id !== id) return n
      const block = change(n.data.block)
      return { ...n, data: { ...n.data, block, title: titleOf(catalog, block) } }
    }))
    setDirty(true)
  }

  const addBlock = (type: BlockType) => {
    const id = `${type.toLowerCase()}-${crypto.randomUUID().slice(0, 8)}`
    const anchor = nodes.find((n) => n.id === selectedId) ?? nodes.at(-1)
    const block: GraphNode = { id, type, config: {}, x: Math.round((anchor?.position.x ?? 80)), y: Math.round((anchor?.position.y ?? 80) + 130) }
    setNodes((all) => [...all.map((n) => ({ ...n, selected: false })), {
      id, type: 'block', position: { x: block.x, y: block.y }, selected: true, data: { block, title: titleOf(catalog, block), problems: [] },
    }])
    setSelectedId(id)
    setDirty(true)
  }

  const removeSelected = () => {
    if (!selected || selected.type === 'Start') return
    setNodes((all) => all.filter((n) => n.id !== selected.id))
    setEdges((all) => all.filter((e) => e.source !== selected.id && e.target !== selected.id))
    setSelectedId(null)
    setDirty(true)
  }

  const generalProblems = problems.filter((p) => !p.nodeId)

  return (
    <div className="flex min-h-0 flex-1 flex-col">
      <div className="flex flex-wrap items-center gap-2 border-b px-5 py-2 pt-3">
        {!readOnly && <>
          <span className="text-[14px] text-muted-foreground">Aggiungi:</span>
          {(['Condition', 'Wait', 'Action', 'End'] as BlockType[]).map((t) => (
            <Button key={t} size="sm" variant="outline" onClick={() => addBlock(t)}><RiAddLine aria-hidden /> {blockLabels[t]}</Button>
          ))}
        </>}
        <span className="flex-1" />
        {!readOnly && <Button size="sm" disabled={!dirty || saving} onClick={() => onSave(toGraph(nodes, edges))}>
          {saving ? 'Salvataggio…' : dirty ? 'Salva bozza' : 'Salvata'}
        </Button>}
      </div>
      {generalProblems.length > 0 && !dirty && (
        <ul className="border-b bg-[#fff8e6] px-5 py-2 text-sm text-[#8a5a00]">
          {generalProblems.map((p) => <li key={p.message}>{p.message}</li>)}
        </ul>
      )}
      <div className="flex min-h-[560px] flex-1">
        <div className="relative min-w-0 flex-1" aria-label="Disegno dell'automazione">
          <ReactFlow nodes={nodes} edges={edges} nodeTypes={nodeTypes} fitView fitViewOptions={{ maxZoom: 1 }} minZoom={0.3}
            onNodesChange={(changes) => {
              onNodesChange(changes)
              if (!readOnly && changes.getByType('position').some((c) => !c.dragging)) setDirty(true)
            }}
            onEdgesChange={(changes) => {
              onEdgesChange(changes)
              if (changes.getByType('remove').length > 0) setDirty(true)
            }}
            onConnect={readOnly ? undefined : onConnect}
            onSelectionChange={({ nodes: sel }) => setSelectedId(sel[0]?.id ?? null)}
            onNodesDelete={() => setDirty(true)}
            nodesDraggable={!readOnly} nodesConnectable={!readOnly} edgesFocusable={!readOnly} elementsSelectable
            deleteKeyCode={readOnly ? null : ['Backspace', 'Delete']} proOptions={{ hideAttribution: true }}>
            <Background gap={16} />
            <Controls showInteractive={false} />
          </ReactFlow>
        </div>
        <aside className="w-80 shrink-0 overflow-y-auto border-l px-4 py-3 text-[14px]" aria-label="Impostazioni del blocco">
          {selected
            ? <BlockSettings block={selected} catalog={catalog} readOnly={readOnly}
                problems={nodes.find((n) => n.id === selected.id)?.data.problems ?? []}
                onChange={(change) => updateBlock(selected.id, change)} onRemove={removeSelected} />
            : <p className="text-sm text-muted-foreground">
                Seleziona un blocco per vederne le impostazioni. {!readOnly && 'Trascina dal pallino in basso di un blocco al blocco successivo per collegarli; per togliere una freccia selezionala e premi Canc.'}
              </p>}
        </aside>
      </div>
    </div>
  )
}

function BlockSettings({ block, catalog, readOnly, problems, onChange, onRemove }: {
  block: GraphNode; catalog: Catalog | undefined; readOnly: boolean; problems: string[]
  onChange: (change: (b: GraphNode) => GraphNode) => void; onRemove: () => void
}) {
  const key = kindKey[block.type]
  const defs = catalog ? definitionsOf(catalog, block.type) : []
  const def = definitionOf(catalog, block)
  const groups = [...new Set(defs.map((d) => d.group))]
  const set = (field: string, value: ConfigValue) => onChange((b) => {
    const config = { ...b.config }
    if (value === null || value === '' || (Array.isArray(value) && value.length === 0)) delete config[field]
    else config[field] = value
    return { ...b, config }
  })

  return (
    <div className="space-y-4">
      <div className="flex items-center justify-between">
        <h3 className="text-[15px] font-medium text-title">{blockLabels[block.type]}</h3>
        {!readOnly && block.type !== 'Start' && <Button size="sm" variant="ghost" onClick={onRemove}><RiDeleteBinLine aria-hidden /> Elimina</Button>}
      </div>
      {problems.length > 0 && (
        <ul className="space-y-1 rounded-[10px] bg-[#fdecee] px-3 py-2 text-sm text-danger-foreground">{problems.map((p) => <li key={p}>{p}</li>)}</ul>
      )}
      {key && (
        <div className="space-y-1.5">
          <Label htmlFor="block-kind">{block.type === 'Start' ? 'Quando parte' : block.type === 'Wait' ? 'Come aspetta' : 'Cosa fa'}</Label>
          <select id="block-kind" className={selectClass} disabled={readOnly} value={String(block.config[key] ?? '')}
            onChange={(e) => onChange((b) => ({ ...b, config: e.target.value ? { [key]: e.target.value } : {} }))}>
            <option value="">Scegli…</option>
            {groups.map((g) => (
              <optgroup key={g} label={g}>{defs.filter((d) => d.group === g).map((d) => <option key={d.key} value={d.key}>{d.label}</option>)}</optgroup>
            ))}
          </select>
          {def?.help && <p className="text-xs text-muted-foreground">{def.help}</p>}
          {def?.external && catalog && !catalog.activeCampaignConfigured && def.group === 'ActiveCampaign' &&
            <p className="text-xs text-[#8a5a00]">ActiveCampaign non è ancora collegato: gli elenchi sono vuoti.</p>}
        </div>
      )}
      {def?.fields.map((f) => <FieldInput key={f.key} field={f} block={block} catalog={catalog} readOnly={readOnly} onChange={(v) => set(f.key, v)} />)}
      {block.type === 'End' && <p className="text-sm text-muted-foreground">L'esecuzione finisce qui.</p>}
    </div>
  )
}

function FieldInput({ field, block, catalog, readOnly, onChange }: {
  field: BlockField; block: GraphNode; catalog: Catalog | undefined; readOnly: boolean; onChange: (v: ConfigValue) => void
}) {
  const id = `field-${field.key}`
  const value = block.config[field.key]
  const options = optionsOf(catalog, field, block)
  const label = <Label htmlFor={id}>{field.label}{field.required && <span className="text-danger-foreground"> *</span>}</Label>
  const help = field.help && <p className="text-xs text-muted-foreground">{field.help}</p>

  switch (field.kind) {
    case 'Bool':
      return (
        <div className="flex items-center gap-2">
          <Checkbox id={id} checked={value === true} disabled={readOnly} onCheckedChange={(c) => onChange(c === true)} />{label}
        </div>
      )
    case 'Number':
      return (
        <div className="space-y-1.5">{label}
          <Input id={id} type="number" disabled={readOnly} min={field.min ?? undefined} max={field.max ?? undefined}
            value={typeof value === 'number' ? value : ''} onChange={(e) => onChange(e.target.value === '' ? null : Number(e.target.value))} />{help}
        </div>
      )
    case 'TextArea':
      return (
        <div className="space-y-1.5">{label}
          <textarea id={id} className={textareaClass} rows={4} disabled={readOnly} maxLength={2000} value={typeof value === 'string' ? value : ''}
            onChange={(e) => onChange(e.target.value)} />{help}
        </div>
      )
    case 'Select':
      return (
        <div className="space-y-1.5">{label}
          {options
            ? <select id={id} className={selectClass} disabled={readOnly} value={typeof value === 'string' ? value : ''} onChange={(e) => onChange(e.target.value || null)}>
                <option value="">{field.required ? 'Scegli…' : '—'}</option>
                {options.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
              </select>
            : <p className="text-xs text-muted-foreground">{field.options?.includes('{') ? 'Scegli prima il valore da cui dipende.' : 'Elenco non disponibile.'}</p>}
          {help}
        </div>
      )
    case 'MultiSelect':
      return <MultiSelect id={id} label={label} help={help} options={options} readOnly={readOnly} field={field}
        value={Array.isArray(value) ? value : []} onChange={onChange} />
    default:
      return (
        <div className="space-y-1.5">{label}
          <Input id={id} disabled={readOnly} maxLength={500} value={typeof value === 'string' ? value : ''} onChange={(e) => onChange(e.target.value)} />{help}
        </div>
      )
  }
}

function MultiSelect({ id, label, help, options, readOnly, field, value, onChange }: {
  id: string; label: React.ReactNode; help: React.ReactNode; options: { value: string; label: string }[] | undefined; readOnly: boolean
  field: BlockField; value: string[]; onChange: (v: ConfigValue) => void
}) {
  const [filter, setFilter] = useState('')
  if (!options) return <div className="space-y-1.5">{label}<p className="text-xs text-muted-foreground">
    {field.options?.includes('{') ? 'Scegli prima il valore da cui dipende.' : 'Elenco non disponibile.'}</p></div>
  const shown = options.filter((o) => o.label.toLowerCase().includes(filter.toLowerCase()))
  const toggle = (v: string, on: boolean) => onChange(on ? [...value, v] : value.filter((x) => x !== v))
  return (
    <fieldset className="space-y-1.5" id={id}>
      <legend className="mb-1.5">{label}</legend>
      {options.length > 8 && <Input placeholder="Filtra" value={filter} onChange={(e) => setFilter(e.target.value)} aria-label={`Filtra ${field.label}`} />}
      <div className="max-h-48 space-y-1 overflow-y-auto rounded-[10px] border px-2 py-1.5">
        {shown.length === 0 && <p className="text-xs text-muted-foreground">Nessun valore.</p>}
        {shown.map((o) => (
          <label key={o.value} className="flex items-center gap-2 text-sm">
            <Checkbox checked={value.includes(o.value)} disabled={readOnly} onCheckedChange={(c) => toggle(o.value, c === true)} />{o.label}
          </label>
        ))}
      </div>
      {help}
    </fieldset>
  )
}
