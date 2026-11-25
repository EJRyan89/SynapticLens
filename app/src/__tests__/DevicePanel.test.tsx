import { render, screen } from '@testing-library/react'
import { describe, it, expect, vi } from 'vitest'

import DevicePanel from '../validator/DevicePanel.js'
import type { components } from '../api/schema'

type DeviceTimeline = components['schemas']['DeviceTimeline']
type MetricSummary = components['schemas']['MetricSummary']

/**
 * The observation table, which renders only for the selected device.
 *
 * Its own file rather than a case inside `ValidatorWorkspace.test.tsx`: that suite drives the workspace through
 * a mocked API and never selects a device, so the branch under test here is one it cannot reach — and a panel
 * nothing navigates to is a panel nothing guards.
 */
describe('DevicePanel observations', () => {
  const metric = (over: Partial<MetricSummary>): MetricSummary => ({
    metricCode: 151868,
    metricName: 'MDC_VOL_AWAY_TIDAL',
    unit: 'mL',
    count: 3,
    min: 300,
    max: 500,
    mean: 400,
    ...over,
  })

  const device = (over: Partial<DeviceTimeline>): DeviceTimeline => ({
    deviceKey: 'Vent|ICU',
    messageCount: 3,
    first: '2024-01-01T12:00:00Z',
    last: '2024-01-01T12:00:02Z',
    typeBreakdown: { 'ORU^R01': 3 },
    messageIndices: [0, 1, 2],
    gaps: {
      minMs: 0,
      maxMs: 0,
      meanMs: 0,
      medianMs: 0,
      p95Ms: 0,
      p99Ms: 0,
      stdDevMs: 0,
      modalIntervalMs: 0,
      outliers: [],
      suspectedMissingCount: 0,
    },
    metrics: [],
    ...over,
  })

  it('shows nothing until a device is selected', () => {
    render(
      <DevicePanel
        devices={[device({ metrics: [metric({})] })]}
        nonCompliant={[]}
        selected={null}
        onSelect={vi.fn()}
      />,
    )

    expect(screen.queryByText('Observations')).not.toBeInTheDocument()
  })

  it('dates a time range that is not today', () => {
    // A capture replayed years later — the NIST IPEC sample's MSH-7 is in 2012 — read as this afternoon when the
    // range was times alone.
    render(
      <DevicePanel
        devices={[device({ first: '2012-12-05T20:53:33Z', last: '2012-12-05T20:53:40Z' })]}
        nonCompliant={[]}
        selected={null}
        onSelect={vi.fn()}
      />,
    )

    expect(screen.getByText(/2012/)).toBeInTheDocument()
  })

  it('renders the selected device’s metrics', () => {
    render(
      <DevicePanel
        devices={[device({ metrics: [metric({})] })]}
        nonCompliant={[]}
        selected="Vent|ICU"
        onSelect={vi.fn()}
      />,
    )

    expect(screen.getByText('Observations')).toBeInTheDocument()
    expect(screen.getByText('MDC_VOL_AWAY_TIDAL')).toBeInTheDocument()
    expect(screen.getByText('mL')).toBeInTheDocument()
  })

  /**
   * One metric on two scales renders as two rows.
   *
   * The case the backend refuses to merge — Celsius and Fahrenheit have no factor relating them — so the panel
   * has to be able to show a metric twice. React keys on `metricCode` alone would collide here, which is a
   * defect that renders correctly and warns only in the console.
   */
  it('renders a metric once per scale when the units could not be reconciled', () => {
    render(
      <DevicePanel
        devices={[
          device({
            metrics: [
              metric({
                metricCode: 188424,
                metricName: 'MDC_TEMP_ORAL',
                unit: 'MDC_DIM_DEGC',
                count: 1,
                min: 37,
                max: 37,
                mean: 37,
              }),
              metric({
                metricCode: 188424,
                metricName: 'MDC_TEMP_ORAL',
                unit: 'MDC_DIM_FAHR',
                count: 1,
                min: 99,
                max: 99,
                mean: 99,
              }),
            ],
          }),
        ]}
        nonCompliant={[]}
        selected="Vent|ICU"
        onSelect={vi.fn()}
      />,
    )

    expect(screen.getAllByText('MDC_TEMP_ORAL')).toHaveLength(2)
    expect(screen.getByText('MDC_DIM_DEGC')).toBeInTheDocument()
    expect(screen.getByText('MDC_DIM_FAHR')).toBeInTheDocument()
  })

  /**
   * A mean is trimmed rather than shown at full decimal width.
   *
   * The value has to actually repeat for this to test anything: `(300 + 400 + 500) / 3` is exactly 400 and
   * would pass against no formatting at all. `301 / 3` is `100.33333333333333`, which is what a cell shows
   * unformatted — so the assertion names the trimmed form *and* denies the raw one, because asserting only the
   * first would pass on a substring match.
   */
  it('trims a repeating mean instead of printing its full width', () => {
    render(
      <DevicePanel
        devices={[device({ metrics: [metric({ count: 3, min: 100, max: 101, mean: 301 / 3 })] })]}
        nonCompliant={[]}
        selected="Vent|ICU"
        onSelect={vi.fn()}
      />,
    )

    expect(screen.getByText('100.3333')).toBeInTheDocument()
    expect(screen.queryByText(String(301 / 3))).not.toBeInTheDocument()
  })
})
