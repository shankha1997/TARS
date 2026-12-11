import { Pipe, PipeTransform } from '@angular/core';
import { fullDate, timeAgo } from '../core/ticket-meta';

@Pipe({ name: 'timeAgo' })
export class TimeAgoPipe implements PipeTransform {
  transform(value: string | null | undefined): string { return timeAgo(value); }
}

@Pipe({ name: 'fullDate' })
export class FullDatePipe implements PipeTransform {
  transform(value: string | null | undefined): string { return fullDate(value); }
}
