#ifndef BOTBASE_REQUEST_SCHEDULER_H
#define BOTBASE_REQUEST_SCHEDULER_H
#include "request_runtime.h"
#define SCHEDULER_SLOTS 3u
#define SCHEDULER_RESPONSE_BUDGET SBP2_MAX_PAYLOAD
typedef enum { TICKET_EMPTY, TICKET_QUEUED, TICKET_RUNNING, TICKET_SENDING, TICKET_RELEASED } TicketState;
typedef struct { TicketState state; size_t bytes; } RequestTicket;
typedef struct {
    RequestTicket* queue[SCHEDULER_SLOTS];
    RequestTicket* running;
    size_t count, outstanding, reserved;
    size_t peak_outstanding, peak_reserved;
    uint64_t admitted, completed, cancelled;
} RequestScheduler;
/* Caller serializes all operations. Tickets must remain alive until release.
 * Budget includes reservations through transmission, not merely execution. */
bool scheduler_submit(RequestScheduler* s,RequestTicket* t,size_t bytes);
bool scheduler_take(RequestScheduler* s,RequestTicket* t);
bool scheduler_complete(RequestScheduler* s,RequestTicket* t);
bool scheduler_release(RequestScheduler* s,RequestTicket* t);
#endif
