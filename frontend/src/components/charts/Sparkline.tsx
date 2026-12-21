interface SparklineProps {
  data: number[]
  height?: number
}

export default function Sparkline({ data, height = 48 }: SparklineProps) {
  if (data.length === 0) {
    return <div style={{ height, borderBottom: '1px solid var(--border)' }} aria-hidden="true" />
  }

  const width = 100
  const max = Math.max(1, ...data.map(v => Math.max(0, v)))
  const points = data
    .map((value, i) => {
      const x = data.length === 1 ? width / 2 : (i / (data.length - 1)) * width
      const y = height - (Math.max(0, value) / max) * (height - 4) - 2
      return `${x.toFixed(2)},${y.toFixed(2)}`
    })
    .join(' ')

  return (
    <svg
      viewBox={`0 0 ${width} ${height}`}
      width="100%"
      height={height}
      preserveAspectRatio="none"
      role="img"
      aria-label="Sparkline"
      style={{ display: 'block' }}
    >
      <polyline
        points={points}
        fill="none"
        stroke="var(--accent)"
        strokeWidth={2}
        strokeLinejoin="round"
        strokeLinecap="round"
        vectorEffect="non-scaling-stroke"
        style={{ transition: 'all .4s ease' }}
      />
    </svg>
  )
}
