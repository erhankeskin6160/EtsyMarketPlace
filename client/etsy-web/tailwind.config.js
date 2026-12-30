/** @type {import('tailwindcss').Config} */
module.exports = {
  content: ['./src/**/*.{html,ts}'],
  darkMode: 'class',
  theme: {
    extend: {
      fontFamily: {
        sans: ['Inter', '-apple-system', 'BlinkMacSystemFont', '"Segoe UI"', 'Roboto', 'sans-serif'],
        mono: ['"JetBrains Mono"', 'ui-monospace', 'SFMono-Regular', 'Menlo', 'monospace']
      },
      colors: {
        canvas: 'var(--bg-canvas)',
        sidebar: 'var(--bg-sidebar)',
        surface: {
          DEFAULT: 'var(--bg-surface)',
          subtle: 'var(--bg-surface-subtle)',
          hover: 'var(--bg-surface-hover)',
          elevated: 'var(--bg-surface-elevated)'
        },
        input: 'var(--bg-input)',
        line: {
          DEFAULT: 'var(--border-subtle)',
          strong: 'var(--border-strong)',
          focus: 'var(--border-focus)'
        },
        ink: {
          DEFAULT: 'var(--text-primary)',
          secondary: 'var(--text-secondary)',
          muted: 'var(--text-muted)'
        },
        brand: {
          DEFAULT: 'var(--accent-brand)',
          hover: 'var(--accent-brand-hover)',
          foreground: 'var(--accent-brand-foreground)',
          soft: 'var(--accent-brand-soft)',
          border: 'var(--accent-brand-border)'
        },
        status: {
          success: 'var(--status-success)',
          'success-soft': 'var(--status-success-soft)',
          'success-border': 'var(--status-success-border)',
          danger: 'var(--status-danger)',
          'danger-soft': 'var(--status-danger-soft)',
          'danger-border': 'var(--status-danger-border)',
          warning: 'var(--status-warning)',
          'warning-soft': 'var(--status-warning-soft)',
          'warning-border': 'var(--status-warning-border)',
          info: 'var(--status-info)',
          'info-soft': 'var(--status-info-soft)',
          'info-border': 'var(--status-info-border)'
        }
      },
      borderRadius: {
        sm: 'var(--radius-sm)',
        md: 'var(--radius-md)',
        lg: 'var(--radius-lg)',
        xl: 'var(--radius-xl)'
      },
      boxShadow: {
        'ps-xs': 'var(--shadow-xs)',
        'ps-sm': 'var(--shadow-sm)',
        'ps-md': 'var(--shadow-md)',
        'ps-lg': 'var(--shadow-lg)'
      },
      zIndex: {
        base: 'var(--z-base)',
        header: 'var(--z-header)',
        floating: 'var(--z-floating)',
        'bottom-nav': 'var(--z-bottom-nav)',
        'drawer-backdrop': 'var(--z-drawer-backdrop)',
        drawer: 'var(--z-drawer)',
        dropdown: 'var(--z-dropdown)',
        'modal-backdrop': 'var(--z-modal-backdrop)',
        modal: 'var(--z-modal)'
      }
    }
  },
  plugins: []
};
