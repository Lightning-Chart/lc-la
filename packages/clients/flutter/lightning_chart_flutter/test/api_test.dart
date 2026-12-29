import 'package:flutter_test/flutter_test.dart';
import 'package:lightning_chart_flutter/lightning_chart_flutter.dart';
import 'package:lightning_chart_flutter/src/chart_session.dart';

class _MockTransport implements LclaTransport {
  final sentMessages = <Map<String, Object?>>[];
  final fireAndForgetMessages = <Map<String, Object?>>[];

  @override
  Future<Map<String, Object?>> send(String id, Uint8ListMessage message) async {
    final meta = bijDecode(message)['meta']! as Map<String, Object?>;
    sentMessages.add(meta);

    return {
      'id': id,
      'type': 'response',
      if (meta['action'] == 'create') 'result': {'chartId': 'chart-1'},
    };
  }

  @override
  void sendFireAndForget(Uint8ListMessage message) {
    final meta = bijDecode(message)['meta']! as Map<String, Object?>;
    fireAndForgetMessages.add(meta);
  }

  @override
  void discardPending() {}
}

void main() {
  for (final legendVisible in <bool?>[false, true, null]) {
    test('serializes legend visibility on creation: $legendVisible', () async {
      final transport = _MockTransport();
      final session = LclaChartSession(
        transport,
        const LclaLicense(key: 'test-license'),
      );

      await session.createChart(XYChartConfig(legendVisible: legendVisible));

      final message = transport.sentMessages.last;
      expect(message['action'], 'create');

      final params = message['params']! as Map<String, Object?>;

      if (legendVisible == null) {
        expect(params.containsKey('legendVisible'), isFalse);
      } else {
        expect(params['legendVisible'], legendVisible);
      }
    });

    test('serializes legend visibility in updates: $legendVisible', () async {
      final transport = _MockTransport();
      final session = LclaChartSession(
        transport,
        const LclaLicense(key: 'test-license'),
      );

      final chart = await session.createChart();

      chart.update(
        UpdateXYChartConfig(
          title: 'Updated title',
          legendVisible: legendVisible,
        ),
      );

      final message = transport.fireAndForgetMessages.single;
      expect(message['action'], 'update');

      final params = message['params']! as Map<String, Object?>;

      if (legendVisible == null) {
        expect(params.containsKey('legendVisible'), isFalse);
      } else {
        expect(params['legendVisible'], legendVisible);
      }
    });
  }

  test('queues dataset cleanup after chart disposal', () async {
    final transport = _MockTransport();
    final session = LclaChartSession(
      transport,
      const LclaLicense(key: 'test-license'),
    );

    final chart = await session.createChart();
    transport.fireAndForgetMessages.clear();

    await session.dispose();

    final messages = transport.fireAndForgetMessages;
    expect(messages, hasLength(2));

    for (final message in messages) {
      expect(message['category'], 'lifecycle');
      expect(message['action'], 'dispose');
      expect(message['clientId'], messages.first['clientId']);
    }

    expect(messages.first['chartId'], chart.chartId);
    expect(messages.last.containsKey('chartId'), isFalse);
  });
  test('creates axes before queuing title, datasets, and series', () async {
    final transport = _MockTransport();
    final session = LclaChartSession(
      transport,
      const LclaLicense(key: 'test-license'),
    );

    final chart = await session.createChart(
      const XYChartConfig(
        title: 'Chart title',
        animationsEnabled: false,
        dataSets: [
          DataSetConfig(
            id: 'dataset',
            columns: [
              DataSetColumnConfig(
                id: 'x',
                dataPattern: DataPattern.progressive,
              ),
              DataSetColumnConfig(id: 'y'),
            ],
          ),
        ],
        axes: [
          AxisConfig(
            axis: AxisTarget.y,
            opposite: true,
            interval: AxisIntervalConfig(
              start: 0,
              end: 100,
              stopAxisAfter: false,
            ),
          ),
        ],
        series: [
          LineSeriesConfig(
            id: 'series-1',
            dataSetId: 'dataset',
            x: 'x',
            y: 'y',
          ),
        ],
      ),
    );

    expect(chart.chartId, 'chart-1');
    expect(transport.sentMessages, hasLength(2));

    final meta = transport.sentMessages.last;
    expect(meta['category'], 'lifecycle');
    expect(meta['action'], 'create');

    final params = meta['params']! as Map<String, Object?>;
    expect(params.containsKey('title'), isFalse);
    expect(params.containsKey('dataSets'), isFalse);
    expect(params.containsKey('series'), isFalse);
    expect(params['animationsEnabled'], false);
    expect(params['axes'], [
      {
        'axis': 'y',
        'opposite': true,
        'interval': {'start': 0, 'end': 100, 'stopAxisAfter': false},
      },
    ]);

    // Title, datasets, and series are queued in that order.
    final updates = transport.fireAndForgetMessages;
    expect(updates, hasLength(3));

    for (final update in updates) {
      expect(update['category'], 'config');
      expect(update['action'], 'update');
      expect(update['chartId'], chart.chartId);
    }

    expect(updates[0]['params'], {'title': 'Chart title'});
    expect(updates[1]['params'], {
      'dataSets': [
        {
          'id': 'dataset',
          'columns': [
            {'id': 'x', 'dataPattern': 'progressive'},
            {'id': 'y'},
          ],
        },
      ],
    });
    expect(updates[2]['params'], {
      'series': [
        {
          'id': 'series-1',
          'type': 'line',
          'dataSetId': 'dataset',
          'x': 'x',
          'y': 'y',
        },
      ],
    });
  });

  test('serializes partial updates and dataset removal requests', () async {
    final transport = _MockTransport();
    final session = LclaChartSession(
      transport,
      const LclaLicense(key: 'test-license'),
    );

    final chart = await session.createChart(
      const XYChartConfig(
        dataSets: [
          DataSetConfig(
            id: 'old-data',
            columns: [
              DataSetColumnConfig(id: 'x'),
              DataSetColumnConfig(id: 'y'),
            ],
          ),
        ],
        series: [
          LineSeriesConfig(
            id: 'series-1',
            name: 'Series name',
            dataSetId: 'old-data',
            x: 'x',
            y: 'y',
          ),
        ],
      ),
    );

    chart.update(
      const UpdateXYChartConfig(
        dataSets: [
          DataSetConfig(
            id: 'new-data',
            columns: [
              DataSetColumnConfig(id: 'x'),
              DataSetColumnConfig(id: 'y'),
            ],
          ),
          UpdateDataSetConfig(id: 'old-data', remove: true),
        ],
        axes: [
          UpdateAxisConfig(
            axis: AxisTarget.y,
            title: '',
            interval: AxisIntervalConfig(end: 100, stopAxisAfter: false),
          ),
        ],
        series: [
          UpdateLineSeriesConfig(
            id: 'series-1',
            dataSetId: 'new-data',
            color: '#FFD400',
          ),
        ],
      ),
    );

    // Two initial configuration messages, followed by the explicit update.
    expect(transport.fireAndForgetMessages, hasLength(3));

    final meta = transport.fireAndForgetMessages.last;
    expect(meta['category'], 'config');
    expect(meta['action'], 'update');
    expect(meta['chartId'], chart.chartId);

    expect(meta['params'], {
      'dataSets': [
        {
          'id': 'new-data',
          'columns': [
            {'id': 'x'},
            {'id': 'y'},
          ],
        },
        {'id': 'old-data', 'remove': true},
      ],
      'axes': [
        {
          'axis': 'y',
          'title': '',
          'interval': {'end': 100, 'stopAxisAfter': false},
        },
      ],
      'series': [
        {
          'id': 'series-1',
          'type': 'line',
          'dataSetId': 'new-data',
          'color': '#FFD400',
        },
      ],
    });
  });

  for (final entry in <DataOrder?, String?>{
    null: null,
    DataOrder.columns: 'columns',
    DataOrder.rows: 'rows',
  }.entries) {
    test('serializes static heatmap creation: ${entry.value}', () async {
      final transport = _MockTransport();
      final session = LclaChartSession(
        transport,
        const LclaLicense(key: 'test-license'),
      );

      final chart = await session.createChart(
        XYChartConfig(
          axes: const [
            AxisConfig(id: 'axis-x', axis: AxisTarget.x),
            AxisConfig(id: 'axis-y', axis: AxisTarget.y),
          ],
          series: [
            HeatmapSeriesConfig(
              id: 'heatmap',
              name: 'Intensity',
              columns: 2,
              rows: 3,
              dataOrder: entry.key,
              xAxisId: 'axis-x',
              yAxisId: 'axis-y',
              start: const PointConfig(x: 10, y: 20),
              step: const PointConfig(x: 2, y: 5),
              palette: const PaletteConfig(
                steps: [
                  PaletteStepConfig(value: 0, color: '#000000'),
                  PaletteStepConfig(value: 100, color: '#FFFFFF'),
                ],
                interpolate: true,
              ),
            ),
          ],
        ),
      );

      expect(transport.fireAndForgetMessages, hasLength(1));
      final meta = transport.fireAndForgetMessages.single;

      expect(meta['category'], 'config');
      expect(meta['action'], 'update');
      expect(meta['chartId'], chart.chartId);
      expect(meta['params'], {
        'series': [
          {
            'id': 'heatmap',
            'type': 'heatmap',
            'name': 'Intensity',
            'columns': 2,
            'rows': 3,
            if (entry.value != null) 'dataOrder': entry.value,
            'xAxisId': 'axis-x',
            'yAxisId': 'axis-y',
            'start': {'x': 10, 'y': 20},
            'step': {'x': 2, 'y': 5},
            'palette': {
              'steps': [
                {'value': 0, 'color': '#000000'},
                {'value': 100, 'color': '#FFFFFF'},
              ],
              'interpolate': true,
            },
          },
        ],
      });
    });
  }

  test('serializes static heatmap updates and removal', () async {
    final transport = _MockTransport();
    final session = LclaChartSession(
      transport,
      const LclaLicense(key: 'test-license'),
    );

    final chart = await session.createChart(
      const XYChartConfig(
        series: [HeatmapSeriesConfig(id: 'heatmap', columns: 2, rows: 3)],
      ),
    );

    chart.update(
      const UpdateXYChartConfig(
        series: [
          UpdateHeatmapSeriesConfig(
            id: 'heatmap',
            name: '',
            start: PointConfig(x: 10, y: 20),
            step: PointConfig(x: 2, y: 5),
            palette: PaletteConfig(
              steps: [
                PaletteStepConfig(value: 0, color: '#0000FF'),
                PaletteStepConfig(value: 100, color: '#FF0000'),
              ],
              interpolate: false,
            ),
          ),
        ],
      ),
    );

    expect(transport.fireAndForgetMessages, hasLength(2));
    expect(transport.fireAndForgetMessages.last['params'], {
      'series': [
        {
          'id': 'heatmap',
          'type': 'heatmap',
          'name': '',
          'start': {'x': 10, 'y': 20},
          'step': {'x': 2, 'y': 5},
          'palette': {
            'steps': [
              {'value': 0, 'color': '#0000FF'},
              {'value': 100, 'color': '#FF0000'},
            ],
            'interpolate': false,
          },
        },
      ],
    });

    chart.update(
      const UpdateXYChartConfig(
        series: [UpdateHeatmapSeriesConfig(id: 'heatmap', remove: true)],
      ),
    );

    expect(transport.fireAndForgetMessages, hasLength(3));
    expect(transport.fireAndForgetMessages.last['params'], {
      'series': [
        {'id': 'heatmap', 'type': 'heatmap', 'remove': true},
      ],
    });
  });

  for (final entry in <ScrollDimension?, String?>{
    null: null,
    ScrollDimension.columns: 'columns',
    ScrollDimension.rows: 'rows',
  }.entries) {
    test('serializes scrolling heatmap creation: ${entry.value}', () async {
      final transport = _MockTransport();
      final session = LclaChartSession(
        transport,
        const LclaLicense(key: 'test-license'),
      );

      final chart = await session.createChart(
        XYChartConfig(
          axes: const [
            AxisConfig(id: 'axis-x', axis: AxisTarget.x),
            AxisConfig(id: 'axis-y', axis: AxisTarget.y),
          ],
          series: [
            ScrollingHeatmapSeriesConfig(
              id: 'heatmap',
              name: 'Intensity',
              resolution: 3,
              scrollDimension: entry.key,
              xAxisId: 'axis-x',
              yAxisId: 'axis-y',
              start: const PointConfig(x: 0, y: 0),
              step: const PointConfig(x: 2, y: 5),
              dataCleaning: const DataCleaningConfig(minDataPointCount: 1000),
              palette: const PaletteConfig(
                steps: [
                  PaletteStepConfig(value: 0, color: '#0000FF'),
                  PaletteStepConfig(value: 100, color: '#FF0000'),
                ],
                interpolate: true,
              ),
            ),
          ],
        ),
      );

      expect(transport.fireAndForgetMessages, hasLength(1));
      final meta = transport.fireAndForgetMessages.single;

      expect(meta['category'], 'config');
      expect(meta['action'], 'update');
      expect(meta['chartId'], chart.chartId);
      expect(meta['params'], {
        'series': [
          {
            'id': 'heatmap',
            'type': 'scrollingHeatmap',
            'name': 'Intensity',
            'resolution': 3,
            if (entry.value != null) 'scrollDimension': entry.value,
            'xAxisId': 'axis-x',
            'yAxisId': 'axis-y',
            'start': {'x': 0, 'y': 0},
            'step': {'x': 2, 'y': 5},
            'dataCleaning': {'minDataPointCount': 1000},
            'palette': {
              'steps': [
                {'value': 0, 'color': '#0000FF'},
                {'value': 100, 'color': '#FF0000'},
              ],
              'interpolate': true,
            },
          },
        ],
      });
    });
  }

  test('serializes scrolling heatmap updates and removal', () async {
    final transport = _MockTransport();
    final session = LclaChartSession(
      transport,
      const LclaLicense(key: 'test-license'),
    );

    final chart = await session.createChart(
      const XYChartConfig(
        series: [
          ScrollingHeatmapSeriesConfig(
            id: 'heatmap',
            resolution: 3,
            scrollDimension: ScrollDimension.columns,
          ),
        ],
      ),
    );

    final creationParams =
        transport.fireAndForgetMessages.single['params']!
            as Map<String, Object?>;
    final creationSeries =
        (creationParams['series']! as List<Object?>).single
            as Map<String, Object?>;

    expect(creationSeries.containsKey('dataCleaning'), isFalse);

    chart.update(
      const UpdateXYChartConfig(
        series: [
          UpdateScrollingHeatmapSeriesConfig(
            id: 'heatmap',
            name: '',
            start: PointConfig(x: 0, y: 10),
            dataCleaning: DataCleaningConfig(minDataPointCount: 2000),
            palette: PaletteConfig(
              steps: [
                PaletteStepConfig(value: 0, color: '#000000'),
                PaletteStepConfig(value: 100, color: '#FFFFFF'),
              ],
              interpolate: false,
            ),
          ),
        ],
      ),
    );

    expect(transport.fireAndForgetMessages, hasLength(2));
    expect(transport.fireAndForgetMessages.last['params'], {
      'series': [
        {
          'id': 'heatmap',
          'type': 'scrollingHeatmap',
          'name': '',
          'start': {'x': 0, 'y': 10},
          'dataCleaning': {'minDataPointCount': 2000},
          'palette': {
            'steps': [
              {'value': 0, 'color': '#000000'},
              {'value': 100, 'color': '#FFFFFF'},
            ],
            'interpolate': false,
          },
        },
      ],
    });

    chart.update(
      const UpdateXYChartConfig(
        series: [
          UpdateScrollingHeatmapSeriesConfig(id: 'heatmap', remove: true),
        ],
      ),
    );

    expect(transport.fireAndForgetMessages, hasLength(3));
    expect(transport.fireAndForgetMessages.last['params'], {
      'series': [
        {'id': 'heatmap', 'type': 'scrollingHeatmap', 'remove': true},
      ],
    });
  });

  test('serializes scatter colorBy and palette', () async {
    final transport = _MockTransport();
    final session = LclaChartSession(
      transport,
      const LclaLicense(key: 'test-license'),
    );

    final chart = await session.createChart();
    transport.fireAndForgetMessages.clear();

    chart.update(
      const UpdateXYChartConfig(
        series: [
          ScatterSeriesConfig(
            id: 'scatter',
            dataSetId: 'measurements',
            x: 'time',
            y: 'pressure',
            colorBy: 'temperature',
            palette: PaletteConfig(
              steps: [
                PaletteStepConfig(value: 0, color: '#0000FF'),
                PaletteStepConfig(value: 100, color: '#FF0000'),
              ],
            ),
          ),
        ],
      ),
    );

    expect(transport.fireAndForgetMessages.single['params'], {
      'series': [
        {
          'id': 'scatter',
          'type': 'scatter',
          'dataSetId': 'measurements',
          'x': 'time',
          'y': 'pressure',
          'colorBy': 'temperature',
          'palette': {
            'steps': [
              {'value': 0, 'color': '#0000FF'},
              {'value': 100, 'color': '#FF0000'},
            ],
          },
        },
      ],
    });
  });
}
