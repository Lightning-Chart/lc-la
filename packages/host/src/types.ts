/** Message categories for LCLA protocol */
export type MessageCategory = 'lifecycle' | 'config' | 'data'

/** Common JSON envelope present in every BIJ message */
export interface MessageEnvelope {
  id: string
  category: MessageCategory
  action: string
  clientId?: string
  chartId?: string
  dataSetId?: string
  seriesId?: string
  params?: Record<string, unknown>
}

/** Response sent back to client */
export interface ResponseEnvelope {
  id: string
  type: 'response' | 'error'
  result?: unknown
  error?: string
}

export type LclaTheme = 'darkGold' | 'light' | 'lightNature' | 'turquoiseHexagon' | 'cyberSpace'

export type AxisTarget = 'x' | 'y'

export type ScrollStrategy = 'scrolling' | 'fitting' | 'expansion'

export type TickStrategy = 'numeric' | 'dateTime' | 'time'

export type DataPattern = 'progressive' | 'regressive' | null

// Dataset configuration
export interface DataSetColumnConfig {
  id: string
  dataPattern?: DataPattern
}

export interface UpdateDataSetConfig {
  id: string
  maxSampleCount?: number
  remove?: boolean
}

export interface DataSetConfig {
  id: string
  columns: DataSetColumnConfig[]
  maxSampleCount?: number
}

// Retained for context.ConfigureDataSets().
export interface ConfigureDataSetsParams {
  datasets: (DataSetConfig | UpdateDataSetConfig)[]
}

// Axis configuration
export interface AxisIntervalConfig {
  start?: number
  end?: number
  animate?: number | boolean
  stopAxisAfter?: boolean
}

export interface AxisDefaultIntervalConfig {
  start?: number
  end?: number
  length?: number
}

export interface UpdateAxisConfig {
  id?: string
  /** Without an ID, orientation selects the corresponding default axis */
  axis?: AxisTarget
  title?: string
  interval?: AxisIntervalConfig
  defaultInterval?: AxisDefaultIntervalConfig
  tickStrategy?: TickStrategy
  scrollStrategy?: ScrollStrategy
  remove?: boolean
}

export interface AxisConfig {
  id?: string
  axis: AxisTarget,
  title?: string
  interval?: AxisIntervalConfig
  defaultInterval?: AxisDefaultIntervalConfig
  tickStrategy?: TickStrategy
  scrollStrategy?: ScrollStrategy
  opposite?: boolean
  stackIndex?: number
  parallelIndex?: number
}

// Palette steps map numeric values to hexadecimal colors
export interface PaletteStepConfig {
  value: number
  color: string
}

export interface PaletteConfig {
  steps: PaletteStepConfig[]
  interpolate?: boolean
}

export interface DataCleaningConfig {
  /** Minimum number of samples retained when cleaning out-of-view data. */
  minDataPointCount: number
}

// Series configuration
export interface UpdateLineSeriesConfig {
  id: string
  type?: 'line'
  name?: string
  dataSetId?: string
  x?: string
  y?: string
  color?: string
  colorBy?: string
  palette?: PaletteConfig
  remove?: boolean
}

export interface LineSeriesConfig {
  id: string
  type?: 'line'
  name?: string
  dataSetId: string
  x: string
  y: string
  xAxisId?: string
  yAxisId?: string
  color?: string
  colorBy?: string
  palette?: PaletteConfig
}

export interface UpdateScatterSeriesConfig {
  id: string
  type: 'scatter'
  name?: string
  dataSetId?: string
  x?: string
  y?: string
  color?: string
  colorBy?: string
  palette?: PaletteConfig
  remove?: boolean
}

export interface ScatterSeriesConfig {
  id: string
  type: 'scatter'
  name?: string
  dataSetId: string
  x: string
  y: string
  xAxisId?: string
  yAxisId?: string
  color?: string
  colorBy?: string
  palette?: PaletteConfig
}

export interface UpdateLineScatterSeriesConfig {
  id: string
  type: 'line+scatter'
  name?: string
  dataSetId?: string
  x?: string
  y?: string
  color?: string
  colorBy?: string
  palette?: PaletteConfig
  remove?: boolean
}

export interface LineScatterSeriesConfig {
  id: string
  type: 'line+scatter'
  name?: string
  dataSetId: string
  x: string
  y: string
  xAxisId?: string
  yAxisId?: string
  color?: string
  colorBy?: string
  palette?: PaletteConfig
}

// Static heatmaps receive matrix samples directly, without a dataset
export interface HeatmapSeriesConfig {
  id: string
  type: 'heatmap'
  name?: string
  columns: number
  rows: number
  dataOrder?: 'columns' | 'rows'
  xAxisId?: string
  yAxisId?: string
  start?: { x: number; y: number }
  step?: { x: number; y: number }
  palette?: PaletteConfig
}

export interface UpdateHeatmapSeriesConfig {
  id: string
  type: 'heatmap'
  name?: string
  start?: { x: number; y: number }
  step?: { x: number; y: number }
  palette?: PaletteConfig
  remove?: boolean
}

// Scrolling heatmaps receive matrix samples directly, without a dataset
export interface ScrollingHeatmapSeriesConfig {
  id: string
  type: 'scrollingHeatmap'
  name?: string
  resolution: number
  scrollDimension?: 'columns' | 'rows'
  xAxisId?: string
  yAxisId?: string
  start?: { x: number; y: number }
  step?: { x: number; y: number }
  palette?: PaletteConfig
  dataCleaning?: DataCleaningConfig
}

export interface UpdateScrollingHeatmapSeriesConfig {
  id: string
  type: 'scrollingHeatmap'
  name?: string
  start?: { x: number; y: number }
  step?: { x: number; y: number }
  palette?: PaletteConfig
  dataCleaning?: DataCleaningConfig
  remove?: boolean
}

export type SeriesConfig =
  | LineSeriesConfig
  | ScatterSeriesConfig
  | LineScatterSeriesConfig
  | HeatmapSeriesConfig
  | ScrollingHeatmapSeriesConfig

export type UpdateSeriesConfig =
  | UpdateLineSeriesConfig
  | UpdateScatterSeriesConfig
  | UpdateLineScatterSeriesConfig
  | UpdateHeatmapSeriesConfig
  | UpdateScrollingHeatmapSeriesConfig

// Chart creation
export interface XYChartConfig {
  title?: string
  containerId?: string
  animationsEnabled?: boolean
  legendVisible?: boolean
  dataSets?: DataSetConfig[]
  axes?: AxisConfig[]
  series?: SeriesConfig[]
}

export interface CreateChartParams extends XYChartConfig {
  type: 'xy'
}

export interface UpdateXYChartConfig {
  title?: string
  legendVisible?: boolean
  dataSets?: (DataSetConfig | UpdateDataSetConfig)[]
  axes?: (AxisConfig | UpdateAxisConfig)[]
  series?: (SeriesConfig | UpdateSeriesConfig)[]
}

// Matrix data actions (data/setMatrix, data/invalidateMatrix, data/appendMatrix).
// Target a series by seriesId. Values are always a flat float32 BIJ part named "values",
// interpreted in the dataOrder / scrollDimension the series was created with.
export interface InvalidateMatrixParams {
  iColumn: number
  iRow: number
  columns: number
  rows: number
}

export interface AppendMatrixParams {
  /** Number of values per appended sample (= series resolution). values.length must be a multiple of it. */
  sampleLength: number
  /** Starting grid sample index. Omit to append after existing samples. */
  iSample?: number
}