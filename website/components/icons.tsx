// Small line icons from the design, all on a 16 unit grid.
type IconProps = { size?: number; style?: React.CSSProperties };

function line(paths: React.ReactNode, width = 1.5) {
  return function Icon({ size, style }: IconProps) {
    return (
      <svg width={size} height={size} style={style} viewBox="0 0 16 16" fill="none" stroke="currentColor" strokeWidth={width}>
        {paths}
      </svg>
    );
  };
}

export const CopyIcon = line(
  <>
    <rect x="5" y="5" width="8.5" height="8.5" rx="1.5" />
    <path d="M11 5V3.5A1 1 0 0 0 10 2.5H3.5a1 1 0 0 0-1 1V10a1 1 0 0 0 1 1H5" />
  </>,
);
export const PageIcon = line(
  <>
    <path d="M3 2.5h7l3 3v8H3z" />
    <path d="M10 2.5v3h3" />
  </>,
);
export const BookIcon = line(
  <>
    <path d="M2 3.5c2-1 4-1 6 .5 2-1.5 4-1.5 6-.5v9c-2-1-4-1-6 .5-2-1.5-4-1.5-6-.5z" />
    <path d="M8 4v9" />
  </>,
);
export const PlayIcon = line(<path d="M5 3.5v9l7-4.5z" />);
export const ListIcon = line(<path d="M3 4h10M3 8h10M3 12h6" />);
export const MenuIcon = line(<path d="M2.5 4h11M2.5 8h11M2.5 12h11" />);
export const SearchIcon = line(
  <>
    <circle cx="7" cy="7" r="4.5" />
    <path d="m10.5 10.5 3 3" />
  </>,
  1.6,
);
export const CodeIcon = line(<path d="M5 4 1.5 8 5 12M11 4l3.5 4-3.5 4" />, 1.6);
export const DownloadIcon = line(<path d="M8 1.5v9M4.5 7 8 10.5 11.5 7M2.5 13.5h11" />, 1.6);
export const ChatIcon = line(<path d="M2.5 3.5h11v7h-6l-3 2.5v-2.5h-2z" />);
export const ChevronIcon = line(<path d="m4.5 6.5 3.5 3.5 3.5-3.5" />, 1.6);
export const TocIcon = line(<path d="M2.5 4h11M2.5 8h7M2.5 12h9" />);
export const CheckIcon = line(<path d="m3 8.5 3 3 7-7" />, 1.8);
