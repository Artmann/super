// The logo, drawn once and used everywhere with <use href="#mk" />.
// mk is the mark, mk-solid is the one-colour version and mk-tile is the app icon.
export function Sprite() {
  return (
    <svg width="0" height="0" style={{ position: "absolute" }} aria-hidden="true">
      <defs>
        <linearGradient id="mkg" x1="0" y1="0" x2="1" y2="1">
          <stop offset="0" stopColor="#a48bff" />
          <stop offset="1" stopColor="#6a45ff" />
        </linearGradient>
        <symbol id="mk" viewBox="0 0 24 24">
          <rect x="7" y="3" width="15" height="8.4" rx="4.2" fill="url(#mkg)" />
          <rect x="2" y="12.6" width="15" height="8.4" rx="4.2" fill="url(#mkg)" />
          <circle cx="17.8" cy="7.2" r="2.2" fill="#d8ff4a" />
        </symbol>
        <symbol id="mk-solid" viewBox="0 0 24 24">
          <path
            fill="currentColor"
            fillRule="evenodd"
            d="M11.2 3h6.6a4.2 4.2 0 0 1 0 8.4h-6.6a4.2 4.2 0 0 1 0-8.4zM17.8 5a2.2 2.2 0 1 0 0 4.4 2.2 2.2 0 0 0 0-4.4zM6.2 12.6h6.6a4.2 4.2 0 0 1 0 8.4H6.2a4.2 4.2 0 0 1 0-8.4z"
          />
        </symbol>
        <symbol id="mk-tile" viewBox="0 0 24 24">
          <rect width="24" height="24" rx="6.5" fill="url(#mkg)" />
          <g transform="translate(4.8 4.8) scale(.6)">
            <rect x="7" y="3" width="15" height="8.4" rx="4.2" fill="#fff" />
            <rect x="2" y="12.6" width="15" height="8.4" rx="4.2" fill="#fff" opacity=".72" />
            <circle cx="17.8" cy="7.2" r="2.4" fill="#d8ff4a" />
          </g>
        </symbol>
      </defs>
    </svg>
  );
}

export function Mark({ id = "mk", size, style }: { id?: string; size?: number; style?: React.CSSProperties }) {
  return (
    <svg width={size} height={size} style={style}>
      <use href={`#${id}`} />
    </svg>
  );
}
