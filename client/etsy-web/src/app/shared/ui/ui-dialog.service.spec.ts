import { TestBed } from '@angular/core/testing';
import { UiDialogService } from './ui-dialog.service';

describe('UiDialogService', () => {
  let service: UiDialogService;

  beforeEach(() => {
    TestBed.configureTestingModule({});
    service = TestBed.inject(UiDialogService);
  });

  it('resolves true when confirmed and clears active dialog', async () => {
    const promise = service.confirm({
      title: 'Delete item',
      message: 'Are you sure?'
    });

    expect(service.activeDialog()?.title).toBe('Delete item');
    service.respond(true);

    expect(await promise).toBeTrue();
    expect(service.activeDialog()).toBeNull();
  });

  it('resolves false when dismissed', async () => {
    const promise = service.confirm({
      title: 'Disconnect',
      message: 'Proceed?'
    });

    service.respond(false);
    expect(await promise).toBeFalse();
    expect(service.activeDialog()).toBeNull();
  });
});
