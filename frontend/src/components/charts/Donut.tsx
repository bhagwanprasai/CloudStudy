interface DonutSegment {
  label: string
  value: number
  color: string
}

interface DonutProps {
  segments: DonutSegment[]
  size?: number
  thickness?: number
}

export default function Donut({ segments, size = 140, thickness = 22 }: DonutProps) {
  const radius = Math.max(1, (size - thickness) / 2)
  const circumference = 2 * Math.PI * radius
  const center = size / 2
  const total = segments.reduce((sum, s) => sum + Math.max(0, s.value), 0)

  let accumulated = 0
  const circles = total > 0
    ? segments
        .filter(s => s.value > 0)
        .map(segment => {
          const fraction = Math.max(0, segment.value) / total
          const dash = fraction * circumference
          const offset = -accumulated * circumference
          accumulated += fraction
          return (
            <circle
              key={segment.label}
              cx={center}
              cy={center}
              r={radius}
              fill="none"
              stroke={segment.color}
              strokeWidth={thickness}
              strokeDasharray={`${dash} ${circumference - dash}`}
              strokeDashoffset={offset}
              transform={`rotate(-90 ${center} ${center})`}
              style={{ transition: 'stroke-dashoffset .6s ease, stroke-dasharray .6s ease' }}
            >
              <title>{`${segment.label}: ${segment.value}`}</title>
            </circle>
          )
        })
    : []

  return (
    <svg width={size} height={size} viewBox={`0 0 ${size} ${size}`} role="img" aria-label="Donut chart" style={{ flex: 'none' }}>
      <circle
        cx={center}
        cy={center}
        r={radius}
        fill="none"
        stroke="var(--surface-2)"
        strokeWidth={thickness}
      />
      {circles}
    </svg>
  )
}
