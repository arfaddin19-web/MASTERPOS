import { useEffect, useState } from 'react';
import type { CSSProperties } from 'react';
import { fetchProductImage } from '../api/masters';

// Product pictures are served through the authenticated API, so a plain
// <img src="/api/..."> can't request one (no way to attach the bearer token).
// Fetch the blob via axios and show an object URL instead; revokes the old
// URL whenever the product/image changes so we never leak blob URLs.
export function ProductImage({
  productId,
  imagePath,
  className,
  style,
}: {
  productId: string;
  imagePath: string | null;
  className?: string;
  style?: CSSProperties;
}) {
  const [url, setUrl] = useState<string | null>(null);

  useEffect(() => {
    if (!imagePath) {
      setUrl(null);
      return;
    }
    let cancelled = false;
    fetchProductImage(productId)
      .then((blob) => {
        if (cancelled) return;
        setUrl((prev) => {
          if (prev) URL.revokeObjectURL(prev);
          return URL.createObjectURL(blob);
        });
      })
      .catch(() => {
        if (!cancelled) setUrl(null);
      });
    return () => {
      cancelled = true;
    };
  }, [productId, imagePath]);

  if (!imagePath) return null;
  // While the (cached-after-first-load) picture is being fetched, render an
  // empty box of the same size so tiles don't shift around.
  if (!url) return <div className={className} style={style} />;
  return <img className={className} alt="" src={url} style={{ objectFit: 'cover', ...style }} />;
}