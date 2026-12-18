import { useEffect, useRef, useState } from 'react';

/** A finger or mouse signature. Reports a PNG data URL once something is drawn, or null after clearing. */
export function SignaturePad({
  onChange,
  disabled,
}: {
  onChange: (png: string | null) => void;
  disabled?: boolean;
}) {
  const canvas = useRef<HTMLCanvasElement>(null);
  const drawing = useRef(false);
  const [empty, setEmpty] = useState(true);

  useEffect(() => {
    const element = canvas.current;
    if (!element) return;
    const ratio = Math.min(window.devicePixelRatio || 1, 2);
    element.width = element.clientWidth * ratio;
    element.height = element.clientHeight * ratio;
    const context = element.getContext('2d');
    if (!context) return;
    context.scale(ratio, ratio);
    context.lineWidth = 2.4;
    context.lineCap = 'round';
    context.lineJoin = 'round';
    context.strokeStyle = '#19322e';
  }, []);

  function point(event: React.PointerEvent<HTMLCanvasElement>) {
    const bounds = event.currentTarget.getBoundingClientRect();
    return { x: event.clientX - bounds.left, y: event.clientY - bounds.top };
  }

  return (
    <div className="signature-pad">
      <canvas
        ref={canvas}
        aria-label="Signature: draw with a finger or the mouse"
        role="img"
        data-disabled={disabled || undefined}
        onPointerDown={(event) => {
          if (disabled) return;
          const context = event.currentTarget.getContext('2d');
          if (!context) return;
          event.currentTarget.setPointerCapture(event.pointerId);
          drawing.current = true;
          const at = point(event);
          context.beginPath();
          context.moveTo(at.x, at.y);
          context.lineTo(at.x + 0.1, at.y + 0.1);
          context.stroke();
        }}
        onPointerMove={(event) => {
          if (!drawing.current) return;
          const context = event.currentTarget.getContext('2d');
          if (!context) return;
          const at = point(event);
          context.lineTo(at.x, at.y);
          context.stroke();
        }}
        onPointerUp={(event) => {
          if (!drawing.current) return;
          drawing.current = false;
          setEmpty(false);
          onChange(event.currentTarget.toDataURL('image/png'));
        }}
      />
      <div className="signature-actions">
        <span className="muted">{empty ? 'Sign above' : 'Signed'}</span>
        <button
          type="button"
          className="text-button"
          disabled={empty || disabled}
          onClick={() => {
            const element = canvas.current;
            element?.getContext('2d')?.clearRect(0, 0, element.width, element.height);
            setEmpty(true);
            onChange(null);
          }}
        >
          Clear
        </button>
      </div>
    </div>
  );
}
