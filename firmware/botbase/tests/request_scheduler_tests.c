#include "request_scheduler.h"
#include <assert.h>
#include <stdio.h>
int main(void)
{
    RequestScheduler s={0};RequestTicket a={0},b={0},c={0},d={0};
    assert(scheduler_submit(&s,&a,SCHEDULER_RESPONSE_BUDGET));
    assert(scheduler_submit(&s,&b,32));assert(scheduler_submit(&s,&c,64));
    assert(!scheduler_submit(&s,&d,1));assert(!scheduler_take(&s,&b));
    assert(scheduler_take(&s,&a));assert(!scheduler_take(&s,&b));
    assert(!scheduler_release(&s,&a));
    assert(scheduler_complete(&s,&a));assert(!scheduler_take(&s,&b));
    assert(s.reserved==SCHEDULER_RESPONSE_BUDGET);
    assert(scheduler_release(&s,&a));assert(!scheduler_release(&s,&a));
    assert(scheduler_take(&s,&b));assert(scheduler_complete(&s,&b));
    assert(scheduler_take(&s,&c));assert(s.reserved==96);
    assert(scheduler_complete(&s,&c));assert(scheduler_release(&s,&b));assert(s.reserved==64);
    assert(scheduler_release(&s,&c));assert(!s.reserved&&!s.outstanding&&!s.count&&!s.running);
    a=(RequestTicket){0};b=(RequestTicket){0};
    assert(scheduler_submit(&s,&a,16)&&scheduler_submit(&s,&b,16));
    assert(scheduler_release(&s,&a));assert(scheduler_take(&s,&b));
    assert(scheduler_complete(&s,&b)&&scheduler_release(&s,&b));
    assert(!scheduler_submit(&s,&d,SCHEDULER_RESPONSE_BUDGET+1u));
    puts("Scheduler FIFO, admission, cancellation, execution and send-lease budget passed");return 0;
}
