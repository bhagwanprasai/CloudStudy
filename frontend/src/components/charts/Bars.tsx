interface BarsProps {
  data: number[]
  labels?: string[]
  height?: number
}

export default function Bars({ data, labels, height = 90 }: BarsProps) {
  const max = Math.max(1, ...data)
  const showLabels = !!labels && data.length <= 14

  return (
    <div style={{ display: 'flex', flexDirection: 'column', height }}>
      <div
        className="bar-chart"
        style={{
          display: 'flex',
          alignItems: 'flex-end',
          gap: data.length > 14 ? 3 : 8,
          flex: 1,
          height: undefined,
          marginTop: 0,
          minHeight: 0,
        }}
      >
        {data.map((value, i) => {
          const label = labels?.[i]
          return (
            <div
              key={i}
              title={label ? `${label}: ${value}` : `${value}`}
              style={{
                flex: 1,
                display: 'flex',
                alignItems: 'flex-end',
                height: '100%',
                minWidth: 0,
              }}
            >
              <div
                className="bar"
                style={{
                  height: `${Math.max(3, (Math.max(0, value) / max) * 100)}%`,
                  minHeight: 3,
                  width: '100%',
                  background: 'var(--accent)',
                  transition: 'height .4s ease',
                }}
              />
            </div>
          )
        })}
      </div>
      {showLabels && (
        <div style={{ display: 'flex', gap: data.length > 14 ? 3 : 8 }}>
          {data.map((_, i) => (
            <div
              key={i}
              className="bar-label"
              style={{ flex: 1, minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}
            >
              {labels?.[i] ?? ''}
            </div>
          ))}
        </div>
      )}
    </div>
  )
}
