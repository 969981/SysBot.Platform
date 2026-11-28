#include "request_scheduler.h"
static void remove_at(RequestScheduler* s,size_t i)
{
    for(size_t j=i+1;j<s->count;j++)s->queue[j-1]=s->queue[j];
    s->queue[--s->count]=NULL;
}
bool scheduler_submit(RequestScheduler* s,RequestTicket* t,size_t bytes)
{
    if(!s || !t || t->state!=TICKET_EMPTY || !bytes || bytes>SCHEDULER_RESPONSE_BUDGET ||
       s->outstanding>=SCHEDULER_SLOTS || s->count>=SCHEDULER_SLOTS)return false;
    t->state=TICKET_QUEUED;t->bytes=bytes;s->queue[s->count++]=t;s->outstanding++;s->admitted++;
    if(s->outstanding>s->peak_outstanding)s->peak_outstanding=s->outstanding;
    return true;
}
bool scheduler_take(RequestScheduler* s,RequestTicket* t)
{
    if(!s || !t || t->state!=TICKET_QUEUED || s->running || !s->count || s->queue[0]!=t ||
       t->bytes>SCHEDULER_RESPONSE_BUDGET-s->reserved)return false;
    remove_at(s,0);s->running=t;s->reserved+=t->bytes;t->state=TICKET_RUNNING;
    if(s->reserved>s->peak_reserved)s->peak_reserved=s->reserved;
    return true;
}
bool scheduler_complete(RequestScheduler* s,RequestTicket* t)
{
    if(!s || !t || t->state!=TICKET_RUNNING || s->running!=t)return false;
    s->running=NULL;t->state=TICKET_SENDING;s->completed++;return true;
}
bool scheduler_release(RequestScheduler* s,RequestTicket* t)
{
    if(!s || !t)return false;
    if(t->state==TICKET_QUEUED){
        size_t i=0;while(i<s->count && s->queue[i]!=t)i++;
        if(i==s->count)return false;
        remove_at(s,i);s->cancelled++;
    }else if(t->state==TICKET_SENDING){
        if(t->bytes>s->reserved)return false;
        s->reserved-=t->bytes;
    }else return false;
    s->outstanding--;t->state=TICKET_RELEASED;return true;
}
