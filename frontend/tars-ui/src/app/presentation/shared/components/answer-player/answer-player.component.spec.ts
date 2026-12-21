import { TestBed } from '@angular/core/testing';
import { ToastService } from '../../../../core/services/toast.service';
import { Narration, NarrationSegment } from '../../../../domain/models';
import { ApiService } from '../../../../infrastructure/api/api.service';
import { AnswerPlayerComponent, pickFrame } from './answer-player.component';

const seg = (index: number, stepNumber: number, startSec: number, endSec: number, imageIds: number[]): NarrationSegment => ({
  index,
  stepNumber,
  text: `part ${index}`,
  startSec,
  endSec,
  imageIds
});

const SEGMENTS = [seg(0, 0, 0, 4, [10]), seg(1, 1, 4, 8, []), seg(2, 2, 8, 12, [20, 21])];

describe('pickFrame', () => {
  it('shows the image of the segment being spoken', () => {
    expect(pickFrame(SEGMENTS, 1)).toEqual({ segmentIndex: 0, imageId: 10 });
  });

  it('keeps the last image when the current step has none', () => {
    expect(pickFrame(SEGMENTS, 5)).toEqual({ segmentIndex: 1, imageId: 10 });
  });

  it('splits a segment with several images evenly', () => {
    expect(pickFrame(SEGMENTS, 9).imageId).toBe(20);
    expect(pickFrame(SEGMENTS, 11).imageId).toBe(21);
  });

  it('rescales server times to the real audio length', () => {
    expect(pickFrame(SEGMENTS, 9, 2).segmentIndex).toBe(1);
  });

  it('previews the first upcoming image before any is due', () => {
    const late = [seg(0, 0, 0, 4, []), seg(1, 1, 4, 8, []), seg(2, 2, 8, 12, [30])];
    expect(pickFrame(late, 1)).toEqual({ segmentIndex: 0, imageId: 30 });
    expect(pickFrame([seg(0, 0, 0, 4, [])], 1).imageId).toBeNull();
  });

  it('handles an empty narration', () => {
    expect(pickFrame([], 3)).toEqual({ segmentIndex: -1, imageId: null });
  });
});

describe('AnswerPlayerComponent', () => {
  it('loads the narration and renders the step images with a caption', async () => {
    const narration: Narration = { messageId: 7, audioBase64: 'AAAA', contentType: 'audio/mpeg', durationSec: 12, segments: SEGMENTS };
    const narrate = vi.fn().mockResolvedValue(narration);
    TestBed.configureTestingModule({
      imports: [AnswerPlayerComponent],
      providers: [
        { provide: ApiService, useValue: { narrate } },
        { provide: ToastService, useValue: { error: vi.fn() } }
      ]
    });
    const fixture = TestBed.createComponent(AnswerPlayerComponent);
    fixture.componentRef.setInput('sessionId', 's-1');
    fixture.componentRef.setInput('messageId', 7);
    fixture.componentRef.setInput('images', [
      { imageId: 10, url: 'a.png', caption: 'Menu', documentName: 'a.docx', pageNumber: 1 },
      { imageId: 20, url: 'b.png', caption: 'Form', documentName: 'a.docx', pageNumber: 1 }
    ]);
    fixture.detectChanges();
    // load() is a plain promise (not an Angular pending task), so let it settle before rendering
    await new Promise(r => setTimeout(r, 0));
    fixture.detectChanges();

    expect((TestBed.inject(ToastService).error as any).mock.calls).toEqual([]);
    expect(narrate).toHaveBeenCalledWith('s-1', 7);
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelectorAll('img.frame').length).toBe(2);
    expect(el.querySelector('img.frame.on')?.getAttribute('src')).toBe('a.png');
    expect(el.querySelector('.caption-text')?.textContent).toContain('part 0');
    expect(el.querySelectorAll('.marker').length).toBe(3);
  });
});
