/**
 * Host state: manages LCJS chart instances, datasets, axes, and series.
 *
 * Datasets are shared within a client context.
 * Series reference their axes. Dataset-backed series also map named columns.
 */

import type { 
    Axis, 
    ChartXY, 
    PointLineAreaSeries,
    HeatmapGridSeriesIntensityValues,
    HeatmapScrollingGridSeriesIntensityValues, 
    LightningChart, 
    DataSetXY, 
    OfficialTheme 
} from '@lightningchart/lcjs'
import type { 
    AxisTarget, 
    AxisConfig, 
    LineSeriesConfig,
    ScatterSeriesConfig,
    LineScatterSeriesConfig,
    HeatmapSeriesConfig,
    ScrollingHeatmapSeriesConfig, 
} from '../types.js'

export interface DataSetState {
  id: string
  dataSet: DataSetXY
  columns: string[]
}

export interface AxisState {
  target: AxisTarget
  axis: Axis
  config: AxisConfig
}

export interface LineSeriesState {
  type: 'line'
  id: string
  series: PointLineAreaSeries
  config: LineSeriesConfig
  xAxis: AxisState
  yAxis: AxisState
}

export interface ScatterSeriesState {
  type: 'scatter'
  id: string
  series: PointLineAreaSeries
  config: ScatterSeriesConfig
  xAxis: AxisState
  yAxis: AxisState
}

export interface LineScatterSeriesState {
  type: 'line+scatter'
  id: string
  series: PointLineAreaSeries
  config: LineScatterSeriesConfig
  xAxis: AxisState
  yAxis: AxisState
}

export interface HeatmapSeriesState {
  type: 'heatmap'
  id: string
  series: HeatmapGridSeriesIntensityValues
  config: HeatmapSeriesConfig
  xAxis: AxisState
  yAxis: AxisState
}

export interface ScrollingHeatmapSeriesState {
  type: 'scrollingHeatmap'
  id: string
  series: HeatmapScrollingGridSeriesIntensityValues
  config: ScrollingHeatmapSeriesConfig
  xAxis: AxisState
  yAxis: AxisState
}

// Each entry identifies its series type and corresponding configuration.
export type SeriesState =
  | LineSeriesState
  | ScatterSeriesState
  | LineScatterSeriesState
  | HeatmapSeriesState
  | ScrollingHeatmapSeriesState

export interface ChartState {
  id: string
  clientId: string
  chart: ChartXY
  series: Map<string, SeriesState>
  axes: Map<string, AxisState>
  defaultXAxis: AxisState
  defaultYAxis: AxisState
  ownsContainer: boolean
}

export class HostState {
  private charts = new Map<string, ChartState>()
  private dataSetsByClient = new Map<string, Map<string, DataSetState>>()
  private lcjs: LightningChart | undefined
  private theme: OfficialTheme | undefined

  setLcjs(lcjs: LightningChart) {
    this.lcjs = lcjs
  }

  setTheme(theme: OfficialTheme) {
    this.theme = theme
  }

  getTheme(): OfficialTheme | undefined {
    return this.theme
  }

  hasLcjs(): boolean {
    return this.lcjs !== undefined
  }

  getLcjs(): LightningChart {
    if (!this.lcjs) throw new Error('LightningChart not initialized')
    return this.lcjs
  }

  addChart(id: string, state: ChartState) {
    this.charts.set(id, state)
  }

  getChart(id: string): ChartState | undefined {
    return this.charts.get(id)
  }

  removeChart(id: string): boolean {
    return this.charts.delete(id)
  }

  getDataSets(clientId: string): Map<string, DataSetState> {
    let dataSets = this.dataSetsByClient.get(clientId)
    if (!dataSets) {
      dataSets = new Map()
      this.dataSetsByClient.set(clientId, dataSets)
    }
    return dataSets
  }

  getDataSet(clientId: string, id: string): DataSetState | undefined {
    return this.dataSetsByClient.get(clientId)?.get(id)
  }

  // Remove this context's datasets when context is disposed.
  removeDataSets(clientId: string): void {
    this.dataSetsByClient.delete(clientId)
  }

  // Dataset can only be removed when there are no series attached to it.
  isDataSetInUse(clientId: string, dataSetId: string): boolean {
    for (const chart of this.charts.values()) {
      if (chart.clientId !== clientId) continue
      for (const series of chart.series.values()) {
        if ('dataSetId' in series.config && series.config.dataSetId === dataSetId) {
          return true
        }
      }
    }
    return false
  }
}

export const hostState = new HostState()
