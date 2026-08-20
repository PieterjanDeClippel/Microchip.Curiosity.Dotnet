/*******************************************************************************
  MPLAB Harmony Application Source File
  
  Company:
    Microchip Technology Inc.
  
  File Name:
    app.c

  Summary:
    This file contains the source code for the MPLAB Harmony application.

  Description:
    This file contains the source code for the MPLAB Harmony application.  It 
    implements the logic of the application's state machine and it may call 
    API routines of other MPLAB Harmony modules in the system, such as drivers,
    system services, and middleware.  However, it does not call any of the
    system interfaces (such as the "Initialize" and "Tasks" functions) of any of
    the modules in the system or make any assumptions about when those functions
    are called.  That is the responsibility of the configuration-specific system
    files.
 *******************************************************************************/

// DOM-IGNORE-BEGIN
/*******************************************************************************
Copyright (c) 2013-2014 released Microchip Technology Inc.  All rights reserved.

Microchip licenses to you the right to use, modify, copy and distribute
Software only when embedded on a Microchip microcontroller or digital signal
controller that is integrated into your product or third party product
(pursuant to the sublicense terms in the accompanying license agreement).

You should refer to the license agreement accompanying this Software for
additional information regarding your rights and obligations.

SOFTWARE AND DOCUMENTATION ARE PROVIDED "AS IS" WITHOUT WARRANTY OF ANY KIND,
EITHER EXPRESS OR IMPLIED, INCLUDING WITHOUT LIMITATION, ANY WARRANTY OF
MERCHANTABILITY, TITLE, NON-INFRINGEMENT AND FITNESS FOR A PARTICULAR PURPOSE.
IN NO EVENT SHALL MICROCHIP OR ITS LICENSORS BE LIABLE OR OBLIGATED UNDER
CONTRACT, NEGLIGENCE, STRICT LIABILITY, CONTRIBUTION, BREACH OF WARRANTY, OR
OTHER LEGAL EQUITABLE THEORY ANY DIRECT OR INDIRECT DAMAGES OR EXPENSES
INCLUDING BUT NOT LIMITED TO ANY INCIDENTAL, SPECIAL, INDIRECT, PUNITIVE OR
CONSEQUENTIAL DAMAGES, LOST PROFITS OR LOST DATA, COST OF PROCUREMENT OF
SUBSTITUTE GOODS, TECHNOLOGY, SERVICES, OR ANY CLAIMS BY THIRD PARTIES
(INCLUDING BUT NOT LIMITED TO ANY DEFENSE THEREOF), OR OTHER SIMILAR COSTS.
 *******************************************************************************/
// DOM-IGNORE-END


// *****************************************************************************
// *****************************************************************************
// Section: Included Files 
// *****************************************************************************
// *****************************************************************************

#include <string.h>

#include "definitions.h"
#include "app.h"

// *****************************************************************************
// *****************************************************************************
// Section: Global Data Definitions
// *****************************************************************************
// *****************************************************************************

/* Recieve data buffer */
uint8_t receiveDataBuffer[64] CACHE_ALIGN;

/* Transmit data buffer */
uint8_t  transmitDataBuffer[64] CACHE_ALIGN;

// *****************************************************************************
/* Application Data

  Summary:
    Holds application data

  Description:
    This structure holds the application's data.

  Remarks:
    This structure should be initialized by the APP_Initialize function.
    
    Application strings and buffers are be defined outside this structure.
*/

APP_DATA appData;

// *****************************************************************************
// *****************************************************************************
// Section: Application Callback Functions
// *****************************************************************************
// *****************************************************************************

USB_DEVICE_HID_EVENT_RESPONSE APP_USBDeviceHIDEventHandler
(
    USB_DEVICE_HID_INDEX iHID,
    USB_DEVICE_HID_EVENT event,
    void * eventData,
    uintptr_t userData
)
{
    USB_DEVICE_HID_EVENT_DATA_REPORT_SENT * reportSent;
    USB_DEVICE_HID_EVENT_DATA_REPORT_RECEIVED * reportReceived;

    /* Check type of event */
    switch (event)
    {
        case USB_DEVICE_HID_EVENT_REPORT_SENT:

            /* The eventData parameter will be USB_DEVICE_HID_EVENT_REPORT_SENT
             * pointer type containing details about the report that was
             * sent. */
            reportSent = (USB_DEVICE_HID_EVENT_DATA_REPORT_SENT *) eventData;
            if(reportSent->handle == appData.txTransferHandle )
            {
                // Transfer progressed.
                appData.hidDataTransmitted = true;
            }
            
            break;

        case USB_DEVICE_HID_EVENT_REPORT_RECEIVED:

            /* The eventData parameter will be USB_DEVICE_HID_EVENT_REPORT_RECEIVED
             * pointer type containing details about the report that was
             * received. */

            reportReceived = (USB_DEVICE_HID_EVENT_DATA_REPORT_RECEIVED *) eventData;
            if(reportReceived->handle == appData.rxTransferHandle )
            {
                // Transfer progressed.
                appData.hidDataReceived = true;
            }
          
            break;

        case USB_DEVICE_HID_EVENT_SET_IDLE:

            /* For now we just accept this request as is. We acknowledge
             * this request using the USB_DEVICE_HID_ControlStatus()
             * function with a USB_DEVICE_CONTROL_STATUS_OK flag */

            USB_DEVICE_ControlStatus(appData.usbDevHandle, USB_DEVICE_CONTROL_STATUS_OK);

            /* Save Idle rate recieved from Host */
            appData.idleRate = ((USB_DEVICE_HID_EVENT_DATA_SET_IDLE*)eventData)->duration;
            break;

        case USB_DEVICE_HID_EVENT_GET_IDLE:

            /* Host is requesting for Idle rate. Now send the Idle rate */
            USB_DEVICE_ControlSend(appData.usbDevHandle, & (appData.idleRate),1);

            /* On successfully reciveing Idle rate, the Host would acknowledge back with a
               Zero Length packet. The HID function drvier returns an event
               USB_DEVICE_HID_EVENT_CONTROL_TRANSFER_DATA_SENT to the application upon
               receiving this Zero Length packet from Host.
               USB_DEVICE_HID_EVENT_CONTROL_TRANSFER_DATA_SENT event indicates this control transfer
               event is complete */

            break;
        default:
            // Nothing to do.
            break;
    }
    return USB_DEVICE_HID_EVENT_RESPONSE_NONE;
}

void APP_USBDeviceEventHandler(USB_DEVICE_EVENT event, void * eventData, uintptr_t context)
{
    switch(event)
    {
        case USB_DEVICE_EVENT_RESET:
        case USB_DEVICE_EVENT_DECONFIGURED:

            /* Host has de configured the device or a bus reset has happened.
             * Device layer is going to de-initialize all function drivers.
             * Hence close handles to all function drivers (Only if they are
             * opened previously. */

            LED_Off(); 
            appData.deviceConfigured = false;
            appData.state = APP_STATE_WAIT_FOR_CONFIGURATION;
            break;

        case USB_DEVICE_EVENT_CONFIGURED:
            LED_On(); 
            /* Set the flag indicating device is configured. */
            appData.deviceConfigured = true;

            /* Save the other details for later use. */
            appData.configurationValue = ((USB_DEVICE_EVENT_DATA_CONFIGURED*)eventData)->configurationValue;

            /* Register application HID event handler */
            USB_DEVICE_HID_EventHandlerSet(USB_DEVICE_HID_INDEX_0, APP_USBDeviceHIDEventHandler, (uintptr_t)&appData);


            break;

        case USB_DEVICE_EVENT_SUSPENDED:
		
			LED_Off();
            break;

        case USB_DEVICE_EVENT_POWER_DETECTED:

            /* VBUS was detected. We can attach the device */

            USB_DEVICE_Attach (appData.usbDevHandle);
            break;

        case USB_DEVICE_EVENT_POWER_REMOVED:
            LED_Off(); 
            /* VBUS is not available */
            USB_DEVICE_Detach(appData.usbDevHandle);
            break;

        /* These events are not used in this demo */
        case USB_DEVICE_EVENT_RESUMED:
            if(appData.deviceConfigured == true)
            {
                LED_On();
            }
            break;
        case USB_DEVICE_EVENT_ERROR:
        default:
            break;
    }
}

// *****************************************************************************
// *****************************************************************************
// Section: Application Local Functions
// *****************************************************************************
// *****************************************************************************

/* Curiosity HID protocol v1 (see PRD.md section 4).
 *
 * OUT report (host -> device), 64 bytes: [cmd][seq][payload ...62]
 * IN  report (device -> host), 64 bytes: [cmd][seq][status][payload ...61]
 *
 * The cmd and seq bytes are echoed verbatim in the reply so the host can
 * correlate responses. Every command produces exactly one reply.
 *
 * Logical output pins (value 1 = LED lit, regardless of electrical polarity):
 *   0 = LED1 (RE4)   1 = LED2 (RE6)      2 = LED3 (RE7)
 *   3 = RGB red (RB10, active low)  4 = RGB green (RB3)  5 = RGB blue (RB2)
 * Logical input pins (bit set = pressed): bit 0 = S1 (RD6)
 */

#define PROTO_VERSION       1
#define FW_VERSION_MAJOR    0
#define FW_VERSION_MINOR    4
#define BOARD_ID            0x01    /* Curiosity PIC32MX470 (DM320103) */
#define OUTPUT_PIN_COUNT    6
#define INPUT_PIN_COUNT     1

#define CMD_GET_INFO        0x01
#define CMD_SET_PIN         0x10
#define CMD_SET_PINS        0x11
#define CMD_CONFIG_PIN      0x12
#define CMD_SET_PWM         0x13
#define CMD_GET_INPUTS      0x20
#define CMD_READ_PIN        0x21
#define CMD_ECHO            0x7F

/* Device-initiated event reports use cmd >= 0xE0 so the host can never
 * mistake them for a command reply. */
#define EVT_INPUTS_CHANGED  0xE0

#define ST_OK               0x00
#define ST_UNKNOWN_CMD      0x01
#define ST_BAD_ARG          0x02

#define PIN_VALUE_OFF       0
#define PIN_VALUE_ON        1
#define PIN_VALUE_TOGGLE    2

/* --- Header GPIO (J17 + mikroBUS A/B) ---------------------------------------
 * Pin ids 16.. map to the expansion headers (user's guide DS70005283B tables
 * 2-6 and appendix A schematics; JTAGEN=OFF frees RB13):
 *   16..19  J17 pins 3..6           = RB13, RE2, RE1, RE0
 *   20..31  mikroBUS A (J5)  order:   AN RST CS SCK MISO MOSI SDA SCL TX RX INT PWM
 *   32..43  mikroBUS B (J10) order:   same
 * Configure with CMD_CONFIG_PIN before use; pins reset as analog/high-Z.
 *
 * PIC32MX port blocks are 0x100 bytes apart and every register has CLR/SET/INV
 * shadows at +4/+8/+12 bytes; the plib relies on the same layout. */

typedef struct
{
    uint8_t port;       /* GPIO_PORT_B .. GPIO_PORT_G (0..5) */
    uint8_t bit;
    bool analog;        /* has an ANSEL bit that must be cleared for digital use */
} HEADER_PIN;

static const HEADER_PIN headerPins[] =
{
    /* 16..19: J17 pins 3..6 */
    { GPIO_PORT_B, 13, true  }, { GPIO_PORT_E, 2,  false }, { GPIO_PORT_E, 1, false }, { GPIO_PORT_E, 0, false },
    /* 20..31: mikroBUS A (J5) */
    { GPIO_PORT_B, 4,  true  }, { GPIO_PORT_E, 3,  false }, { GPIO_PORT_D, 4, false }, { GPIO_PORT_D, 2, false },
    { GPIO_PORT_D, 3,  false }, { GPIO_PORT_D, 5,  false }, { GPIO_PORT_D, 9, false }, { GPIO_PORT_D, 10, false },
    { GPIO_PORT_F, 0,  false }, { GPIO_PORT_F, 1,  false }, { GPIO_PORT_D, 1, false }, { GPIO_PORT_B, 14, true  },
    /* 32..43: mikroBUS B (J10) */
    { GPIO_PORT_B, 11, true  }, { GPIO_PORT_B, 15, true  }, { GPIO_PORT_G, 9, true  }, { GPIO_PORT_G, 6, true  },
    { GPIO_PORT_G, 7,  true  }, { GPIO_PORT_G, 8,  true  }, { GPIO_PORT_F, 4, false }, { GPIO_PORT_F, 5, false },
    { GPIO_PORT_E, 5,  false }, { GPIO_PORT_B, 9,  true  }, { GPIO_PORT_D, 0, false }, { GPIO_PORT_D, 8, false },
};

#define HEADER_PIN_FIRST    16u
#define HEADER_PIN_COUNT    ((uint8_t)(sizeof headerPins / sizeof headerPins[0]))

#define PIN_MODE_INPUT      0
#define PIN_MODE_OUTPUT     1
#define PIN_MODE_PULLUP     2
#define PIN_MODE_PULLDOWN   3

/* reg[0]=value, reg[1]=CLR, reg[2]=SET, reg[3]=INV */
static volatile uint32_t *PortReg(volatile uint32_t *portB_reg, uint8_t port)
{
    return portB_reg + ((uint32_t)port * 0x40u);
}

static const HEADER_PIN *HeaderPin_Lookup(uint8_t pinId)
{
    if (pinId < HEADER_PIN_FIRST || pinId >= HEADER_PIN_FIRST + HEADER_PIN_COUNT)
    {
        return NULL;
    }
    return &headerPins[pinId - HEADER_PIN_FIRST];
}

static void HeaderPin_Configure(const HEADER_PIN *p, uint8_t mode)
{
    uint32_t mask = 1ul << p->bit;

    if (p->analog)
    {
        PortReg(&ANSELB, p->port)[1] = mask;            /* digital */
    }
    PortReg(&CNPUB, p->port)[1] = mask;
    PortReg(&CNPDB, p->port)[1] = mask;

    if (mode == PIN_MODE_OUTPUT)
    {
        PortReg(&LATB, p->port)[1] = mask;              /* start low */
        PortReg(&TRISB, p->port)[1] = mask;             /* output */
    }
    else
    {
        PortReg(&TRISB, p->port)[2] = mask;             /* input */
        if (mode == PIN_MODE_PULLUP)   PortReg(&CNPUB, p->port)[2] = mask;
        if (mode == PIN_MODE_PULLDOWN) PortReg(&CNPDB, p->port)[2] = mask;
    }
}

static void HeaderPin_Set(const HEADER_PIN *p, uint8_t value)
{
    uint32_t mask = 1ul << p->bit;
    volatile uint32_t *lat = PortReg(&LATB, p->port);
    if (value == PIN_VALUE_ON) lat[2] = mask;
    else if (value == PIN_VALUE_OFF) lat[1] = mask;
    else lat[3] = mask;
}

static uint8_t HeaderPin_GetLatch(const HEADER_PIN *p)
{
    return (PortReg(&LATB, p->port)[0] >> p->bit) & 1u;
}

static uint8_t HeaderPin_Read(const HEADER_PIN *p)
{
    return (PortReg(&PORTB, p->port)[0] >> p->bit) & 1u;
}

/* --- RGB software PWM -------------------------------------------------------
 * The three RGB channels (pins 3..5) are driven by an 8-bit software PWM run
 * from the main loop; their latches belong to APP_PwmTask, never write them
 * directly. Digital on/off maps onto duty 255/0, so SET_PIN and SET_PWM stay
 * coherent. The phase counter derives from the free-running core timer
 * (48 MHz): 1024 ticks/step * 256 steps = ~183 Hz, flicker-free. Both factors
 * are powers of two so the phase wraps cleanly with the 32-bit counter. */

#define PWM_TICKS_PER_STEP  1024u

static uint8_t rgbDuty[3];      /* index = pin - 3 (red, green, blue) */

static void APP_PwmTask(void)
{
    uint8_t phase = (uint8_t)(_CP0_GET_COUNT() / PWM_TICKS_PER_STEP);

    /* Active low: On() clears the latch. duty 255 = always lit. */
    if (phase < rgbDuty[0] || rgbDuty[0] == 255u) RGB_LED_RED_On();   else RGB_LED_RED_Off();
    if (phase < rgbDuty[1] || rgbDuty[1] == 255u) RGB_LED_GREEN_On(); else RGB_LED_GREEN_Off();
    if (phase < rgbDuty[2] || rgbDuty[2] == 255u) RGB_LED_BLUE_On();  else RGB_LED_BLUE_Off();
}

static bool OutputPin_Set(uint8_t pin, uint8_t value)
{
    switch (pin)
    {
        case 0: if (value == PIN_VALUE_ON) LED_On();  else if (value == PIN_VALUE_OFF) LED_Off();  else LED_Toggle();  return true;
        case 1: if (value == PIN_VALUE_ON) LED2_On(); else if (value == PIN_VALUE_OFF) LED2_Off(); else LED2_Toggle(); return true;
        case 2: if (value == PIN_VALUE_ON) LED3_On(); else if (value == PIN_VALUE_OFF) LED3_Off(); else LED3_Toggle(); return true;
        case 3:
        case 4:
        case 5:
        {
            uint8_t *duty = &rgbDuty[pin - 3];
            if (value == PIN_VALUE_ON) *duty = 255u;
            else if (value == PIN_VALUE_OFF) *duty = 0u;
            else *duty = (*duty != 0u) ? 0u : 255u;
            return true;
        }
        default: return false;
    }
}

/* Logical state: 1 = lit (RGB counts as lit at any non-zero duty). */
static uint8_t OutputPin_Get(uint8_t pin)
{
    switch (pin)
    {
        case 0: return (uint8_t)LED_Get();
        case 1: return (uint8_t)LED2_Get();
        case 2: return (uint8_t)LED3_Get();
        case 3:
        case 4:
        case 5: return (rgbDuty[pin - 3] != 0u) ? 1u : 0u;
        default: return 0;
    }
}

static uint8_t OutputPins_GetAll(void)
{
    uint8_t bits = 0;
    for (uint8_t i = 0; i < OUTPUT_PIN_COUNT; i++)
    {
        bits |= (uint8_t)(OutputPin_Get(i) << i);
    }
    return bits;
}

static uint8_t InputPins_GetAll(void)
{
    return (SWITCH_Get() == SWITCH_STATE_PRESSED) ? 0x01 : 0x00;
}

/* --- Input debouncing and change events -------------------------------------
 * Sampled every APP_Tasks pass; a raw state must hold for DEBOUNCE_MS before
 * it is committed. The core timer runs at SYSCLK/2 = 48 MHz. */

#define DEBOUNCE_MS         20u
#define DEBOUNCE_TICKS      (48000000u / 1000u * DEBOUNCE_MS)

static uint8_t debouncedInputs;
static uint8_t lastReportedInputs;
static uint8_t rawInputsPrev;
static uint32_t debounceStartTick;
static uint8_t eventCounter;

static void APP_UpdateInputs(void)
{
    uint8_t raw = InputPins_GetAll();
    if (raw != rawInputsPrev)
    {
        rawInputsPrev = raw;
        debounceStartTick = _CP0_GET_COUNT();
    }
    else if (raw != debouncedInputs &&
             (uint32_t)(_CP0_GET_COUNT() - debounceStartTick) >= DEBOUNCE_TICKS)
    {
        debouncedInputs = raw;
    }
}

/* Consumes receiveDataBuffer, fills transmitDataBuffer (always a full reply). */
static void APP_ProcessCommand(void)
{
    uint8_t *rx = appData.receiveDataBuffer;
    uint8_t *tx = appData.transmitDataBuffer;

    memset(tx, 0, 64);
    tx[0] = rx[0];      /* echo cmd */
    tx[1] = rx[1];      /* echo seq */
    tx[2] = ST_OK;

    switch (rx[0])
    {
        case CMD_GET_INFO:
            tx[3] = PROTO_VERSION;
            tx[4] = FW_VERSION_MAJOR;
            tx[5] = FW_VERSION_MINOR;
            tx[6] = BOARD_ID;
            tx[7] = OUTPUT_PIN_COUNT;
            tx[8] = INPUT_PIN_COUNT;
            tx[9] = HEADER_PIN_FIRST;
            tx[10] = HEADER_PIN_COUNT;
            break;

        case CMD_SET_PIN:
        {
            /* rx[2] = pin id (0..5 LEDs, 16.. header), rx[3] = value (0=off, 1=on, 2=toggle) */
            const HEADER_PIN *hp = HeaderPin_Lookup(rx[2]);
            if (rx[3] > PIN_VALUE_TOGGLE || (rx[2] >= OUTPUT_PIN_COUNT && hp == NULL))
            {
                tx[2] = ST_BAD_ARG;
                break;
            }
            tx[3] = rx[2];
            if (hp != NULL)
            {
                HeaderPin_Set(hp, rx[3]);
                tx[4] = HeaderPin_GetLatch(hp);
            }
            else
            {
                OutputPin_Set(rx[2], rx[3]);
                tx[4] = OutputPin_Get(rx[2]);
            }
            break;
        }

        case CMD_CONFIG_PIN:
        {
            /* rx[2] = header pin id, rx[3] = mode (0=input, 1=output, 2=pull-up, 3=pull-down) */
            const HEADER_PIN *hp = HeaderPin_Lookup(rx[2]);
            if (hp == NULL || rx[3] > PIN_MODE_PULLDOWN)
            {
                tx[2] = ST_BAD_ARG;
                break;
            }
            HeaderPin_Configure(hp, rx[3]);
            tx[3] = rx[2];
            tx[4] = rx[3];
            break;
        }

        case CMD_READ_PIN:
        {
            /* rx[2] = pin id; header pins read PORT, LED pins their logical state */
            const HEADER_PIN *hp = HeaderPin_Lookup(rx[2]);
            if (hp == NULL && rx[2] >= OUTPUT_PIN_COUNT)
            {
                tx[2] = ST_BAD_ARG;
                break;
            }
            tx[3] = rx[2];
            tx[4] = (hp != NULL) ? HeaderPin_Read(hp) : OutputPin_Get(rx[2]);
            break;
        }

        case CMD_SET_PINS:
        {
            /* rx[2] = target values bitmask, rx[3] = alter mask (only masked
             * pins change - MCP2221-style, so one command can't clobber
             * unmentioned pins). Reply carries the resulting full state. */
            uint8_t values = rx[2];
            uint8_t alter = rx[3];
            for (uint8_t i = 0; i < OUTPUT_PIN_COUNT; i++)
            {
                if (alter & (1u << i))
                {
                    OutputPin_Set(i, (values >> i) & 1u);
                }
            }
            tx[3] = OutputPins_GetAll();
            break;
        }

        case CMD_SET_PWM:
            /* rx[2] = pin id (3..5, the RGB channels), rx[3] = duty 0..255 */
            if (rx[2] < 3 || rx[2] > 5)
            {
                tx[2] = ST_BAD_ARG;
                break;
            }
            rgbDuty[rx[2] - 3] = rx[3];
            tx[3] = rx[2];
            tx[4] = rx[3];
            break;

        case CMD_GET_INPUTS:
            tx[3] = debouncedInputs;
            break;

        case CMD_ECHO:
            memcpy(&tx[3], &rx[2], 61);
            break;

        default:
            tx[2] = ST_UNKNOWN_CMD;
            break;
    }
}


// *****************************************************************************
// *****************************************************************************
// Section: Application Initialization and State Machine Functions
// *****************************************************************************
// *****************************************************************************

/*******************************************************************************
  Function:
    void APP_Initialize ( void )

  Remarks:
    See prototype in app.h.
 */

void APP_Initialize ( void )
{
    /* Place the App state machine in its initial state. */
    appData.state = APP_STATE_INIT;
    
    appData.usbDevHandle = USB_DEVICE_HANDLE_INVALID;
    appData.deviceConfigured = false;
    appData.txTransferHandle = USB_DEVICE_HID_TRANSFER_HANDLE_INVALID;
    appData.rxTransferHandle = USB_DEVICE_HID_TRANSFER_HANDLE_INVALID;
    appData.hidDataReceived = false;
    appData.hidDataTransmitted = true;
    appData.receiveDataBuffer = &receiveDataBuffer[0];
    appData.transmitDataBuffer = &transmitDataBuffer[0];

    debouncedInputs = InputPins_GetAll();
    lastReportedInputs = debouncedInputs;
    rawInputsPrev = debouncedInputs;
}


/******************************************************************************
  Function:
    void APP_Tasks ( void )

  Remarks:
    See prototype in app.h.
 */

void APP_Tasks (void )
{
    /* The RGB PWM runs regardless of USB state. */
    APP_PwmTask();

    /* Check if device is configured.  See if it is configured with correct
     * configuration value  */

    switch(appData.state)
    {
        case APP_STATE_INIT:

            /* Open the device layer */
            appData.usbDevHandle = USB_DEVICE_Open( USB_DEVICE_INDEX_0, DRV_IO_INTENT_READWRITE );

            if(appData.usbDevHandle != USB_DEVICE_HANDLE_INVALID)
            {
                /* Register a callback with device layer to get event notification (for end point 0) */
                USB_DEVICE_EventHandlerSet(appData.usbDevHandle, APP_USBDeviceEventHandler, 0);

                appData.state = APP_STATE_WAIT_FOR_CONFIGURATION;
            }
            else
            {
                /* The Device Layer is not ready to be opened. We should try
                 * again later. */
            }

            break;

        case APP_STATE_WAIT_FOR_CONFIGURATION:

            if(appData.deviceConfigured == true)
            {
                /* Device is ready to run the main task */
                appData.hidDataReceived = false;
                appData.hidDataTransmitted = true;
                appData.state = APP_STATE_MAIN_TASK;

                /* Place a new read request. */
                USB_DEVICE_HID_ReportReceive (USB_DEVICE_HID_INDEX_0,
                        &appData.rxTransferHandle, appData.receiveDataBuffer, 64);
            }
            break;

        case APP_STATE_MAIN_TASK:

            if(!appData.deviceConfigured)
            {
                /* Device is not configured */
                appData.state = APP_STATE_WAIT_FOR_CONFIGURATION;
            }
            else if( appData.hidDataReceived && appData.hidDataTransmitted )
            {
                /* A command is in and the previous reply is out: process it.
                 * Every command produces exactly one reply report. */

                APP_ProcessCommand();

                appData.hidDataTransmitted = false;
                USB_DEVICE_HID_ReportSend (USB_DEVICE_HID_INDEX_0,
                        &appData.txTransferHandle, appData.transmitDataBuffer, 64 );

                appData.hidDataReceived = false;
                USB_DEVICE_HID_ReportReceive (USB_DEVICE_HID_INDEX_0,
                        &appData.rxTransferHandle, appData.receiveDataBuffer, 64 );
            }
            else
            {
                /* Idle: watch the inputs and push an unsolicited event report
                 * when the debounced state changes. Commands take priority for
                 * the shared transmit buffer. */

                APP_UpdateInputs();

                if( appData.hidDataTransmitted && (debouncedInputs != lastReportedInputs) )
                {
                    lastReportedInputs = debouncedInputs;

                    memset(appData.transmitDataBuffer, 0, 64);
                    appData.transmitDataBuffer[0] = EVT_INPUTS_CHANGED;
                    appData.transmitDataBuffer[1] = eventCounter++;
                    appData.transmitDataBuffer[2] = ST_OK;
                    appData.transmitDataBuffer[3] = debouncedInputs;

                    appData.hidDataTransmitted = false;
                    USB_DEVICE_HID_ReportSend (USB_DEVICE_HID_INDEX_0,
                            &appData.txTransferHandle, appData.transmitDataBuffer, 64 );
                }
            }
        case APP_STATE_ERROR:
            break;
        default:
            break;
    }
}
 

/*******************************************************************************
 End of File
 */

