import React, { useEffect } from 'react';

interface BsModalProps {
  show: boolean;
  title: string;
  icon?: string;
  size?: 'sm' | 'lg';
  onClose: () => void;
  children: React.ReactNode;
  footer?: React.ReactNode;
}

export function BsModal({
  show,
  title,
  icon,
  size,
  onClose,
  children,
  footer,
}: BsModalProps) {
  useEffect(() => {
    if (!show) return;
    document.body.classList.add('modal-open');
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    window.addEventListener('keydown', onKeyDown);
    return () => {
      document.body.classList.remove('modal-open');
      window.removeEventListener('keydown', onKeyDown);
    };
  }, [show, onClose]);

  if (!show) return null;

  const sizeClass = size === 'sm' ? 'modal-sm' : size === 'lg' ? 'modal-lg' : '';

  return (
    <>
      <div
        className="modal-backdrop fade show"
        style={{ zIndex: 1050 }}
        onClick={onClose}
      />
      <div
        className="modal fade show d-block"
        style={{ zIndex: 1055 }}
        tabIndex={-1}
        role="dialog"
        aria-modal="true"
        onClick={(e) => {
          if (e.target === e.currentTarget) onClose();
        }}
      >
        <div className={`modal-dialog modal-dialog-centered modal-dialog-scrollable ${sizeClass}`}>
          <div className="modal-content">
            <div className="modal-header">
              <h5 className="modal-title fs-6 fw-semibold d-flex align-items-center gap-2">
                {icon && (
                  <span className="modal-icon-badge">
                    <i className={`bi ${icon}`} />
                  </span>
                )}
                <span>{title}</span>
              </h5>
              <button
                type="button"
                className="btn-close"
                aria-label="Close"
                onClick={onClose}
              />
            </div>
            <div className="modal-body">{children}</div>
            {footer && <div className="modal-footer">{footer}</div>}
          </div>
        </div>
      </div>
    </>
  );
}
