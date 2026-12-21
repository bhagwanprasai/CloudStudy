import type { ReactNode } from 'react'

interface RingProps {
  /** Progress as a 0–1 fraction (values > 1 are treated as percentages). */
  value: number
  size?: number
  thickness?: number
  children?: ReactNode
}

export default function Ring({ value, size = 120, thickness = 10, children }: RingProps) {
  const normalized = Math.max(0, Math.min(1, value > 1 ? value / 100 : value))
  const radius = Math.max(1, (size - thickness) / 2)
  const circumference = 2 * Math.PI * radius
  const center = size / 2

  return (
    <div style={{ position: 'relative', width: size, height: size, flex: 'none' }}>
      <svg width={size} height={size} viewBox={`0 0 ${size} ${size}`} aria-hidden="true">
        <circle
          cx={center}
          cy={center}
          r={radius}
          fill="none"
          stroke="var(--surface-2)"
          strokeWidth={thickness}
        />
        <circle
          cx={center}
          cy={center}
          r={radius}
          fill="none"
          stroke="var(--accent)"
          strokeWidth={thickness}
          strokeLinecap="round"
          strokeDasharray={circumference}
          strokeDashoffset={circumference * (1 - normalized)}
          transform={`rotate(-90 ${center} ${center})`}
          style={{ transition: 'stroke-dashoffset .6s ease' }}
        />
      </svg>
      {children != null && (
        <div
          style={{
            position: 'absolute',
            inset: 0,
            display: 'flex',
            flexDirection: 'column',
            alignItems: 'center',
            justifyContent: 'center',
            textAlign: 'center',
          }}
        >
          {children}
        </div>
      )}
    </div>
  )
}
