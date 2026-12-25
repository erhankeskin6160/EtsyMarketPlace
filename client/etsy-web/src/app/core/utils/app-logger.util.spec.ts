import { appLogger } from './app-logger.util';

describe('appLogger', () => {
  it('forwards warnings and errors in dev/test mode', () => {
    const warnSpy = spyOn(console, 'warn');
    const errorSpy = spyOn(console, 'error');

    appLogger.warn('[Test] warn message', { code: 1 });
    appLogger.error('[Test] error message', new Error('boom'));

    expect(warnSpy).toHaveBeenCalledWith('[Test] warn message', { code: 1 });
    expect(errorSpy).toHaveBeenCalled();
  });
});
